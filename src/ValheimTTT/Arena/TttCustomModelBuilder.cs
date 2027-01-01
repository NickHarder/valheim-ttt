using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimTTT.Arena
{
    /// <summary>
    /// Pure-C# parsed OBJ geometry container (Unity Left-Handed coordinate space verbatim:
    /// no X-flip and no triangle winding reversal). Testable under net8.0 without Unity runtime.
    /// </summary>
    public sealed class ParsedCustomObjMeshData
    {
        public readonly float[] VerticesX;
        public readonly float[] VerticesY;
        public readonly float[] VerticesZ;
        public readonly float[] UvsX;
        public readonly float[] UvsY;
        public readonly float[] NormalsX;
        public readonly float[] NormalsY;
        public readonly float[] NormalsZ;
        public readonly int[] Triangles;
        public readonly bool HasUvs;
        public readonly bool HasNormals;
        public readonly float MinY;
        public readonly float MaxY;

        public int VertexCount => VerticesX.Length;
        public int TriangleCount => Triangles.Length / 3;

        public ParsedCustomObjMeshData(
            float[] verticesX,
            float[] verticesY,
            float[] verticesZ,
            float[] uvsX,
            float[] uvsY,
            float[] normalsX,
            float[] normalsY,
            float[] normalsZ,
            int[] triangles,
            bool hasUvs,
            bool hasNormals,
            float minY,
            float maxY)
        {
            VerticesX = verticesX;
            VerticesY = verticesY;
            VerticesZ = verticesZ;
            UvsX = uvsX;
            UvsY = uvsY;
            NormalsX = normalsX;
            NormalsY = normalsY;
            NormalsZ = normalsZ;
            Triangles = triangles;
            HasUvs = hasUvs;
            HasNormals = hasNormals;
            MinY = minY;
            MaxY = maxY;
        }
    }

    /// <summary>
    /// Zero-ZDO custom 3D model loader for embedded ValheimTTT assets:
    /// ttt_blood_oath_stone, ttt_iron_torch_brazier, ttt_traitor_rune_bomb, and ttt_detective_astrolabe.
    /// All GPU/Unity asset creation is strictly gated behind <see cref="GUIManager.IsHeadless"/> and
    /// marked <see cref="HideFlags.HideAndDontSave"/> so nothing ever leaks into world saves.
    /// </summary>
    public static class TttCustomModelBuilder
    {
        public const string EmbeddedResourcePrefix = "ValheimTTT.Assets.CustomModels.";

        public const string BloodOathStoneObjFile = "ttt_blood_oath_stone.obj";
        public const string BloodOathStoneAlbedoFile = "ttt_blood_oath_stone_albedo.png";
        public const string BloodOathStoneNormalFile = "ttt_blood_oath_stone_normal.png";
        public const string BloodOathStoneEmissionFile = "ttt_blood_oath_stone_emission.png";

        public const string IronTorchBrazierObjFile = "ttt_iron_torch_brazier.obj";
        public const string IronTorchBrazierAlbedoFile = "ttt_iron_torch_brazier_albedo.png";
        public const string IronTorchBrazierNormalFile = "ttt_iron_torch_brazier_normal.png";
        public const string IronTorchBrazierEmissionFile = "ttt_iron_torch_brazier_emission.png";

        public const string TraitorRuneBombObjFile = "ttt_traitor_rune_bomb.obj";
        public const string TraitorRuneBombAlbedoFile = "ttt_traitor_rune_bomb_albedo.png";
        public const string TraitorRuneBombNormalFile = "ttt_traitor_rune_bomb_normal.png";
        public const string TraitorRuneBombEmissionFile = "ttt_traitor_rune_bomb_emission.png";

        public const string DetectiveAstrolabeObjFile = "ttt_detective_astrolabe.obj";
        public const string DetectiveAstrolabeAlbedoFile = "ttt_detective_astrolabe_albedo.png";
        public const string DetectiveAstrolabeNormalFile = "ttt_detective_astrolabe_normal.png";
        public const string DetectiveAstrolabeEmissionFile = "ttt_detective_astrolabe_emission.png";

        private sealed class CustomModelSpec
        {
            public readonly string Key;
            public readonly string DefaultInstanceName;
            public readonly string AssetPrefix;
            public readonly string ObjFile;
            public readonly string AlbedoFile;
            public readonly string NormalFile;
            public readonly string EmissionFile;
            public readonly string[] DonorPrefabs;
            public readonly float EmissionR;
            public readonly float EmissionG;
            public readonly float EmissionB;
            public readonly float EmissionIntensity;

            public CustomModelSpec(
                string key,
                string defaultInstanceName,
                string assetPrefix,
                string objFile,
                string albedoFile,
                string normalFile,
                string emissionFile,
                string[] donorPrefabs,
                float emissionR,
                float emissionG,
                float emissionB,
                float emissionIntensity)
            {
                Key = key;
                DefaultInstanceName = defaultInstanceName;
                AssetPrefix = assetPrefix;
                ObjFile = objFile;
                AlbedoFile = albedoFile;
                NormalFile = normalFile;
                EmissionFile = emissionFile;
                DonorPrefabs = donorPrefabs;
                EmissionR = emissionR;
                EmissionG = emissionG;
                EmissionB = emissionB;
                EmissionIntensity = emissionIntensity;
            }
        }

        private sealed class CachedModelAssets
        {
            public Mesh? Mesh;
            public Texture2D? Albedo;
            public Texture2D? Normal;
            public Texture2D? Emission;
            public Material? Material;
        }

        private static readonly CustomModelSpec BloodOathStoneSpec = new CustomModelSpec(
            key: "ttt_blood_oath_stone",
            defaultInstanceName: "ValheimTTT_BloodOathStone",
            assetPrefix: "ValheimTTT_BloodOathStone",
            objFile: BloodOathStoneObjFile,
            albedoFile: BloodOathStoneAlbedoFile,
            normalFile: BloodOathStoneNormalFile,
            emissionFile: BloodOathStoneEmissionFile,
            donorPrefabs: new[] { "stone_wall_2x1", "guard_stone" },
            emissionR: 1.0f,
            emissionG: 0.18f,
            emissionB: 0.10f,
            emissionIntensity: 2.2f);

        private static readonly CustomModelSpec IronTorchBrazierSpec = new CustomModelSpec(
            key: "ttt_iron_torch_brazier",
            defaultInstanceName: "ValheimTTT_IronTorchBrazier",
            assetPrefix: "ValheimTTT_IronTorchBrazier",
            objFile: IronTorchBrazierObjFile,
            albedoFile: IronTorchBrazierAlbedoFile,
            normalFile: IronTorchBrazierNormalFile,
            emissionFile: IronTorchBrazierEmissionFile,
            donorPrefabs: new[] { "stone_wall_2x1", "wood_pole_log_4", "guard_stone" },
            emissionR: 1.0f,
            emissionG: 0.56f,
            emissionB: 0.16f,
            emissionIntensity: 2.0f);

        private static readonly CustomModelSpec TraitorRuneBombSpec = new CustomModelSpec(
            key: "ttt_traitor_rune_bomb",
            defaultInstanceName: "ValheimTTT_TraitorRuneBomb",
            assetPrefix: "ValheimTTT_TraitorRuneBomb",
            objFile: TraitorRuneBombObjFile,
            albedoFile: TraitorRuneBombAlbedoFile,
            normalFile: TraitorRuneBombNormalFile,
            emissionFile: TraitorRuneBombEmissionFile,
            donorPrefabs: new[] { "stone_wall_2x1", "guard_stone" },
            emissionR: 1.0f,
            emissionG: 0.18f,
            emissionB: 0.14f,
            emissionIntensity: 2.0f);

        private static readonly CustomModelSpec DetectiveAstrolabeSpec = new CustomModelSpec(
            key: "ttt_detective_astrolabe",
            defaultInstanceName: "ValheimTTT_DetectiveAstrolabe",
            assetPrefix: "ValheimTTT_DetectiveAstrolabe",
            objFile: DetectiveAstrolabeObjFile,
            albedoFile: DetectiveAstrolabeAlbedoFile,
            normalFile: DetectiveAstrolabeNormalFile,
            emissionFile: DetectiveAstrolabeEmissionFile,
            donorPrefabs: new[] { "stone_wall_2x1", "guard_stone" },
            emissionR: 0.26f,
            emissionG: 0.84f,
            emissionB: 1.0f,
            emissionIntensity: 1.9f);

        private static readonly Dictionary<string, CachedModelAssets> CachedAssetsByKey =
            new Dictionary<string, CachedModelAssets>(StringComparer.Ordinal);

        public static byte[]? ReadEmbeddedAssetBytes(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return null;
            }

            Assembly asm = typeof(TttCustomModelBuilder).Assembly;
            string fullName = EmbeddedResourcePrefix + fileName.Trim();
            using Stream? stream = asm.GetManifestResourceStream(fullName);
            if (stream == null)
            {
                return null;
            }

            using var ms = new MemoryStream((int)Math.Max(256L, stream.Length));
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        public static string? ReadEmbeddedAssetText(string fileName)
        {
            byte[]? bytes = ReadEmbeddedAssetBytes(fileName);
            if (bytes == null || bytes.Length == 0)
            {
                return null;
            }

            return Encoding.UTF8.GetString(bytes);
        }

        /// <summary>
        /// Parses a Wavefront OBJ file verbatim in Unity Left-Handed coordinate space:
        /// preserves exact (x, y, z) coordinates (NO X-negation) and exact (i0, i1, i2) triangle winding
        /// (NO vertex reversal), welding identical (v, vt, vn) corner tuples.
        /// </summary>
        public static ParsedCustomObjMeshData ParseObjText(string objText)
        {
            if (string.IsNullOrWhiteSpace(objText))
            {
                throw new ArgumentException("OBJ text is empty.", nameof(objText));
            }

            var rawVx = new List<float>(512);
            var rawVy = new List<float>(512);
            var rawVz = new List<float>(512);
            var rawU = new List<float>(256);
            var rawV = new List<float>(256);
            var rawNx = new List<float>(512);
            var rawNy = new List<float>(512);
            var rawNz = new List<float>(512);

            var weldedVx = new List<float>(512);
            var weldedVy = new List<float>(512);
            var weldedVz = new List<float>(512);
            var weldedU = new List<float>(512);
            var weldedV = new List<float>(512);
            var weldedNx = new List<float>(512);
            var weldedNy = new List<float>(512);
            var weldedNz = new List<float>(512);
            var triangles = new List<int>(2560);

            var cornerMap = new Dictionary<(int v, int vt, int vn), int>(1024);
            var faceCornerIndices = new List<int>(8);
            bool anyUv = false;
            bool anyNormal = false;
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;

            using var reader = new StringReader(objText);
            string? rawLine;
            while ((rawLine = reader.ReadLine()) != null)
            {
                string line = rawLine.Trim();
                if (line.Length < 2 || line[0] == '#')
                {
                    continue;
                }

                if (line.StartsWith("v ", StringComparison.Ordinal))
                {
                    string[] parts = SplitWhitespace(line);
                    if (parts.Length >= 4 &&
                        TryParseFloat(parts[1], out float x) &&
                        TryParseFloat(parts[2], out float y) &&
                        TryParseFloat(parts[3], out float z))
                    {
                        // Unity Left-Handed verbatim: do NOT negate X.
                        rawVx.Add(x);
                        rawVy.Add(y);
                        rawVz.Add(z);
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
                else if (line.StartsWith("vt ", StringComparison.Ordinal))
                {
                    string[] parts = SplitWhitespace(line);
                    if (parts.Length >= 3 &&
                        TryParseFloat(parts[1], out float u) &&
                        TryParseFloat(parts[2], out float v))
                    {
                        rawU.Add(u);
                        rawV.Add(v);
                    }
                }
                else if (line.StartsWith("vn ", StringComparison.Ordinal))
                {
                    string[] parts = SplitWhitespace(line);
                    if (parts.Length >= 4 &&
                        TryParseFloat(parts[1], out float nx) &&
                        TryParseFloat(parts[2], out float ny) &&
                        TryParseFloat(parts[3], out float nz))
                    {
                        rawNx.Add(nx);
                        rawNy.Add(ny);
                        rawNz.Add(nz);
                    }
                }
                else if (line.StartsWith("f ", StringComparison.Ordinal))
                {
                    string[] parts = SplitWhitespace(line);
                    if (parts.Length < 4)
                    {
                        continue;
                    }

                    faceCornerIndices.Clear();
                    for (int p = 1; p < parts.Length; p++)
                    {
                        if (!TryParseObjCorner(
                                parts[p],
                                rawVx.Count,
                                rawU.Count,
                                rawNx.Count,
                                out int vi,
                                out int vti,
                                out int vni))
                        {
                            continue;
                        }

                        var key = (vi, vti, vni);
                        if (!cornerMap.TryGetValue(key, out int weldedIndex))
                        {
                            weldedIndex = weldedVx.Count;
                            cornerMap[key] = weldedIndex;

                            weldedVx.Add(rawVx[vi]);
                            weldedVy.Add(rawVy[vi]);
                            weldedVz.Add(rawVz[vi]);

                            if (vti >= 0)
                            {
                                anyUv = true;
                                weldedU.Add(rawU[vti]);
                                weldedV.Add(rawV[vti]);
                            }
                            else
                            {
                                weldedU.Add(0f);
                                weldedV.Add(0f);
                            }

                            if (vni >= 0)
                            {
                                anyNormal = true;
                                weldedNx.Add(rawNx[vni]);
                                weldedNy.Add(rawNy[vni]);
                                weldedNz.Add(rawNz[vni]);
                            }
                            else
                            {
                                weldedNx.Add(0f);
                                weldedNy.Add(1f);
                                weldedNz.Add(0f);
                            }
                        }

                        faceCornerIndices.Add(weldedIndex);
                    }

                    // Preserve exact Unity LH clockwise winding verbatim (NO index reversal).
                    for (int k = 1; k + 1 < faceCornerIndices.Count; k++)
                    {
                        triangles.Add(faceCornerIndices[0]);
                        triangles.Add(faceCornerIndices[k]);
                        triangles.Add(faceCornerIndices[k + 1]);
                    }
                }
            }

            if (float.IsInfinity(minY)) minY = 0f;
            if (float.IsInfinity(maxY)) maxY = 0f;

            return new ParsedCustomObjMeshData(
                weldedVx.ToArray(),
                weldedVy.ToArray(),
                weldedVz.ToArray(),
                weldedU.ToArray(),
                weldedV.ToArray(),
                weldedNx.ToArray(),
                weldedNy.ToArray(),
                weldedNz.ToArray(),
                triangles.ToArray(),
                anyUv,
                anyNormal,
                minY,
                maxY);
        }

        /// <summary>
        /// Creates a zero-ZDO client visual instance of the custom 3D Blood-Oath Runestone.
        /// Returns null on headless servers or if assets fail to load.
        /// </summary>
        public static GameObject? CreateBloodOathStoneInstance(
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            return CreateModelInstance(BloodOathStoneSpec, instanceName, worldPos, worldRot, parent);
        }

        /// <summary>
        /// Creates a zero-ZDO client visual instance of the custom 3D wrought-iron standing fire-brazier.
        /// Returns null on headless servers or if assets fail to load.
        /// </summary>
        public static GameObject? CreateIronTorchBrazierInstance(
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            return CreateModelInstance(IronTorchBrazierSpec, instanceName, worldPos, worldRot, parent);
        }

        /// <summary>
        /// Creates a zero-ZDO client visual instance of the custom 3D Traitor Rune-Bomb (planted C4).
        /// Returns null on headless servers or if assets fail to load.
        /// </summary>
        public static GameObject? CreateTraitorRuneBombInstance(
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            return CreateModelInstance(TraitorRuneBombSpec, instanceName, worldPos, worldRot, parent);
        }

        /// <summary>
        /// Creates a zero-ZDO client visual instance of the custom 3D Detective Brass Astrolabe.
        /// Returns null on headless servers or if assets fail to load.
        /// </summary>
        public static GameObject? CreateDetectiveAstrolabeInstance(
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            return CreateModelInstance(DetectiveAstrolabeSpec, instanceName, worldPos, worldRot, parent);
        }

        private static GameObject? CreateModelInstance(
            CustomModelSpec spec,
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            Mesh? mesh = GetOrBuildMesh(spec);
            if (mesh == null)
            {
                return null;
            }

            Material? material = GetOrBuildMaterial(spec);
            if (material == null)
            {
                return null;
            }

            var go = new GameObject(string.IsNullOrWhiteSpace(instanceName) ? spec.DefaultInstanceName : instanceName);
            go.hideFlags = HideFlags.HideAndDontSave;
            if (parent != null)
            {
                go.transform.SetParent(parent, worldPositionStays: false);
            }

            go.transform.position = worldPos;
            go.transform.rotation = worldRot;
            go.transform.localScale = Vector3.one;

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;

            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            return go;
        }

        public static void Dispose()
        {
            if (GUIManager.IsHeadless())
            {
                CachedAssetsByKey.Clear();
                return;
            }

            foreach (CachedModelAssets assets in CachedAssetsByKey.Values)
            {
                if (assets.Material != null)
                {
                    UnityEngine.Object.Destroy(assets.Material);
                    assets.Material = null;
                }

                if (assets.Albedo != null)
                {
                    UnityEngine.Object.Destroy(assets.Albedo);
                    assets.Albedo = null;
                }

                if (assets.Normal != null)
                {
                    UnityEngine.Object.Destroy(assets.Normal);
                    assets.Normal = null;
                }

                if (assets.Emission != null)
                {
                    UnityEngine.Object.Destroy(assets.Emission);
                    assets.Emission = null;
                }

                if (assets.Mesh != null)
                {
                    UnityEngine.Object.Destroy(assets.Mesh);
                    assets.Mesh = null;
                }
            }

            CachedAssetsByKey.Clear();
        }

        private static CachedModelAssets GetOrCreateCacheBucket(string key)
        {
            if (!CachedAssetsByKey.TryGetValue(key, out CachedModelAssets? bucket) || bucket == null)
            {
                bucket = new CachedModelAssets();
                CachedAssetsByKey[key] = bucket;
            }

            return bucket;
        }

        private static Mesh? GetOrBuildMesh(CustomModelSpec spec)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            CachedModelAssets cache = GetOrCreateCacheBucket(spec.Key);
            if (cache.Mesh != null)
            {
                return cache.Mesh;
            }

            string? objText = ReadEmbeddedAssetText(spec.ObjFile);
            if (string.IsNullOrWhiteSpace(objText))
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Missing embedded custom model '{spec.ObjFile}'.");
                return null;
            }

            ParsedCustomObjMeshData parsed = ParseObjText(objText!);
            if (parsed.VertexCount == 0 || parsed.Triangles.Length == 0)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Parsed empty mesh for '{spec.ObjFile}'.");
                return null;
            }

            int vCount = parsed.VertexCount;
            var vertices = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            var normals = new Vector3[vCount];

            for (int i = 0; i < vCount; i++)
            {
                vertices[i] = new Vector3(parsed.VerticesX[i], parsed.VerticesY[i], parsed.VerticesZ[i]);
                uvs[i] = new Vector2(parsed.UvsX[i], parsed.UvsY[i]);
                normals[i] = new Vector3(parsed.NormalsX[i], parsed.NormalsY[i], parsed.NormalsZ[i]);
            }

            var mesh = new Mesh
            {
                name = spec.AssetPrefix + "_Mesh",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices
            };

            if (parsed.HasUvs)
            {
                mesh.uv = uvs;
            }

            if (parsed.HasNormals)
            {
                mesh.normals = normals;
            }

            mesh.triangles = parsed.Triangles;

            if (!parsed.HasNormals)
            {
                mesh.RecalculateNormals();
            }

            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            cache.Mesh = mesh;
            return cache.Mesh;
        }

        private static Texture2D? LoadEmbeddedPngTexture(string fileName, string texName, bool linear)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            byte[]? pngBytes = ReadEmbeddedAssetBytes(fileName);
            if (pngBytes == null || pngBytes.Length == 0)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Missing embedded custom texture '{fileName}'.");
                return null;
            }

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear: linear)
            {
                name = texName,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };

            if (!ImageConversion.LoadImage(tex, pngBytes, markNonReadable: false))
            {
                UnityEngine.Object.Destroy(tex);
                Jotunn.Logger.LogWarning($"[ValheimTTT] ImageConversion.LoadImage failed for '{fileName}'.");
                return null;
            }

            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Repeat;
            return tex;
        }

        private static Material? GetOrBuildMaterial(CustomModelSpec spec)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            CachedModelAssets cache = GetOrCreateCacheBucket(spec.Key);
            if (cache.Material != null)
            {
                return cache.Material;
            }

            if (cache.Albedo == null)
            {
                cache.Albedo = LoadEmbeddedPngTexture(
                    spec.AlbedoFile,
                    spec.AssetPrefix + "_Albedo",
                    linear: false);
            }

            if (cache.Normal == null)
            {
                cache.Normal = LoadEmbeddedPngTexture(
                    spec.NormalFile,
                    spec.AssetPrefix + "_Normal",
                    linear: true);
            }

            if (cache.Emission == null)
            {
                cache.Emission = LoadEmbeddedPngTexture(
                    spec.EmissionFile,
                    spec.AssetPrefix + "_Emission",
                    linear: false);
            }

            Material? mat = CloneValheimPieceMaterial(spec.DonorPrefabs);
            if (mat == null)
            {
                return null;
            }

            mat.name = spec.AssetPrefix + "_Mat";
            mat.hideFlags = HideFlags.HideAndDontSave;

            if (cache.Albedo != null && mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", cache.Albedo);
                mat.SetTextureScale("_MainTex", Vector2.one);
                mat.SetTextureOffset("_MainTex", Vector2.zero);
            }

            if (mat.HasProperty("_MainTex_ST"))
            {
                mat.SetVector("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f));
            }

            if (mat.HasProperty("_MetalTex"))
            {
                mat.SetTexture("_MetalTex", null);
            }

            if (mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", null);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", Color.white);
            }

            if (cache.Normal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", cache.Normal);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
                if (mat.HasProperty("_BumpMap_ST"))
                {
                    mat.SetVector("_BumpMap_ST", new Vector4(1f, 1f, 0f, 0f));
                }
                mat.EnableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_BumpScale"))
            {
                mat.SetFloat("_BumpScale", 1.35f);
            }

            if (mat.HasProperty("_RippleDistance"))
            {
                mat.SetFloat("_RippleDistance", 0f);
            }

            if (mat.HasProperty("_ValueNoise"))
            {
                mat.SetFloat("_ValueNoise", 0f);
            }

            if (cache.Emission != null && mat.HasProperty("_EmissionMap"))
            {
                mat.SetTexture("_EmissionMap", cache.Emission);
                mat.SetTextureScale("_EmissionMap", Vector2.one);
                mat.SetTextureOffset("_EmissionMap", Vector2.zero);
                if (mat.HasProperty("_EmissionMap_ST"))
                {
                    mat.SetVector("_EmissionMap_ST", new Vector4(1f, 1f, 0f, 0f));
                }
            }

            if (mat.HasProperty("_EmissionColor"))
            {
                mat.SetColor(
                    "_EmissionColor",
                    new Color(spec.EmissionR, spec.EmissionG, spec.EmissionB, 1.0f) * spec.EmissionIntensity);
                mat.EnableKeyword("_EMISSION");
            }

            cache.Material = mat;
            return cache.Material;
        }

        private static Material? CloneValheimPieceMaterial(string[] donorPrefabs)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            Material? template = null;
            if (donorPrefabs != null)
            {
                for (int i = 0; i < donorPrefabs.Length; i++)
                {
                    template = TryFindPieceMaterialFromPrefab(donorPrefabs[i]);
                    if (template != null)
                    {
                        break;
                    }
                }
            }

            template ??= TryFindPieceMaterialFromPrefab("stone_wall_2x1")
                ?? TryFindPieceMaterialFromPrefab("guard_stone");

            if (template != null)
            {
                return new Material(template);
            }

            Shader? shader = Shader.Find("Custom/Piece") ?? Shader.Find("Standard");
            if (shader == null)
            {
                return null;
            }

            return new Material(shader);
        }

        private static Material? TryFindPieceMaterialFromPrefab(string prefabName)
        {
            if (ZNetScene.instance == null || string.IsNullOrEmpty(prefabName))
            {
                return null;
            }

            GameObject? prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                return null;
            }

            MeshRenderer[] renderers = prefab.GetComponentsInChildren<MeshRenderer>(false);
            Material? pieceFallback = null;
            Material? fallback = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer? r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                Material[] mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material? candidate = mats[m];
                    if (candidate == null || candidate.shader == null)
                    {
                        continue;
                    }

                    string shaderName = candidate.shader.name ?? string.Empty;
                    if (string.Equals(shaderName, "Custom/Piece", StringComparison.Ordinal))
                    {
                        return candidate;
                    }

                    if (pieceFallback == null &&
                        shaderName.IndexOf("Piece", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        pieceFallback = candidate;
                    }

                    if (fallback == null)
                    {
                        fallback = candidate;
                    }
                }
            }

            return pieceFallback ?? fallback;
        }

        private static string[] SplitWhitespace(string line)
        {
            return line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool TryParseFloat(string raw, out float value)
        {
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseObjCorner(
            string token,
            int vCount,
            int vtCount,
            int vnCount,
            out int vi,
            out int vti,
            out int vni)
        {
            vi = -1;
            vti = -1;
            vni = -1;

            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            string[] segs = token.Split('/');
            if (segs.Length == 0 || !TryResolveObjIndex(segs[0], vCount, out vi))
            {
                return false;
            }

            if (segs.Length >= 2 && segs[1].Length > 0)
            {
                TryResolveObjIndex(segs[1], vtCount, out vti);
            }

            if (segs.Length >= 3 && segs[2].Length > 0)
            {
                TryResolveObjIndex(segs[2], vnCount, out vni);
            }

            return true;
        }

        private static bool TryResolveObjIndex(string raw, int count, out int resolved)
        {
            resolved = -1;
            if (count <= 0 || !int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) || idx == 0)
            {
                return false;
            }

            int zeroBased = idx > 0 ? idx - 1 : count + idx;
            if (zeroBased < 0 || zeroBased >= count)
            {
                return false;
            }

            resolved = zeroBased;
            return true;
        }
    }
}
