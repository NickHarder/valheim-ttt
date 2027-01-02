using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimTTT.Death;
using ValheimTTT.UI;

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
        public const float BloodOathBaseVerticalOffsetMeters = 0.16f;
        public const float BloodOathClearingApronRadiusMeters = 2.95f;
        public const float BloodOathClearingApronWorldYOffsetMeters = 0.02f;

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
            emissionR: 2.45f,
            emissionG: 0.22f,
            emissionB: 0.08f,
            emissionIntensity: 1.0f);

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

        public const float AstrolabeRotorCentroidMinY = 0.68f;
        public const float AstrolabeRotorOriginY = 0.92f;

        private static readonly Dictionary<string, CachedModelAssets> CachedAssetsByKey =
            new Dictionary<string, CachedModelAssets>(StringComparer.Ordinal);

        private static Mesh? _astrolabeBaseMesh;
        private static Mesh? _astrolabeRotorMesh;
        private static Mesh? _bloodOathSkirtMesh;
        private static Mesh? _bloodOathApronMesh;
        private static Texture2D? _bloodOathApronAlbedo;
        private static Texture2D? _bloodOathApronNormal;
        private static Material? _bloodOathApronMaterial;
        private static Texture2D? _softFlameGlowTexture;
        private static Material? _additiveFlameMaterial;
        private static Material? _softEmberMaterial;
        private static AudioClip? _divinerChimeClip;

        private sealed class TttModelLightFlicker : MonoBehaviour
        {
            public Light? TargetLight;
            public float BaseIntensity = 2.1f;
            public float Amplitude = 0.24f;
            public float Speed = 6.0f;
            public float PhaseOffset;

            private void Update()
            {
                if (TargetLight == null)
                {
                    return;
                }

                float t = Time.unscaledTime * Speed + PhaseOffset;
                float wave = Mathf.Sin(t) * 0.62f + Mathf.Sin(t * 2.41f + 1.3f) * 0.38f;
                TargetLight.intensity = Mathf.Max(0.45f, BaseIntensity + wave * Amplitude);
            }
        }

        internal static void SetLightFlickerBaseIntensity(Light? light, float baseIntensity)
        {
            if (light == null)
            {
                return;
            }

            TttModelLightFlicker? flicker = light.GetComponent<TttModelLightFlicker>();
            if (flicker != null)
            {
                flicker.BaseIntensity = baseIntensity;
            }
        }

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
        /// Partitions parsed <c>ttt_detective_astrolabe</c> OBJ triangles into stationary base geometry
        /// and rotating upper celestial rings/orb geometry (triangle centroid <c>cy &gt; 0.68f</c>,
        /// with rotor vertices translated by <c>-(0f, 0.92f, 0f)</c> so local origin is the ring center).
        /// Pure-C# for direct net8.0 unit testing.
        /// </summary>
        public static void PartitionAstrolabeObjTriangles(
            ParsedCustomObjMeshData parsed,
            out ParsedCustomObjMeshData baseMeshData,
            out ParsedCustomObjMeshData rotorMeshData)
        {
            if (parsed == null)
            {
                throw new ArgumentNullException(nameof(parsed));
            }

            var baseVx = new List<float>(parsed.VertexCount);
            var baseVy = new List<float>(parsed.VertexCount);
            var baseVz = new List<float>(parsed.VertexCount);
            var baseU = new List<float>(parsed.VertexCount);
            var baseV = new List<float>(parsed.VertexCount);
            var baseNx = new List<float>(parsed.VertexCount);
            var baseNy = new List<float>(parsed.VertexCount);
            var baseNz = new List<float>(parsed.VertexCount);
            var baseTris = new List<int>(parsed.Triangles.Length);
            var baseRemap = new Dictionary<int, int>(parsed.VertexCount);

            var rotorVx = new List<float>(parsed.VertexCount);
            var rotorVy = new List<float>(parsed.VertexCount);
            var rotorVz = new List<float>(parsed.VertexCount);
            var rotorU = new List<float>(parsed.VertexCount);
            var rotorV = new List<float>(parsed.VertexCount);
            var rotorNx = new List<float>(parsed.VertexCount);
            var rotorNy = new List<float>(parsed.VertexCount);
            var rotorNz = new List<float>(parsed.VertexCount);
            var rotorTris = new List<int>(parsed.Triangles.Length);
            var rotorRemap = new Dictionary<int, int>(parsed.VertexCount);

            float baseMinY = float.PositiveInfinity;
            float baseMaxY = float.NegativeInfinity;
            float rotorMinY = float.PositiveInfinity;
            float rotorMaxY = float.NegativeInfinity;

            int triLen = parsed.Triangles.Length;
            for (int t = 0; t + 2 < triLen; t += 3)
            {
                int i0 = parsed.Triangles[t];
                int i1 = parsed.Triangles[t + 1];
                int i2 = parsed.Triangles[t + 2];
                float cy = (parsed.VerticesY[i0] + parsed.VerticesY[i1] + parsed.VerticesY[i2]) / 3.0f;

                if (cy > AstrolabeRotorCentroidMinY)
                {
                    rotorTris.Add(AddPartitionVertex(
                        parsed, i0, AstrolabeRotorOriginY,
                        rotorRemap, rotorVx, rotorVy, rotorVz, rotorU, rotorV, rotorNx, rotorNy, rotorNz,
                        ref rotorMinY, ref rotorMaxY));
                    rotorTris.Add(AddPartitionVertex(
                        parsed, i1, AstrolabeRotorOriginY,
                        rotorRemap, rotorVx, rotorVy, rotorVz, rotorU, rotorV, rotorNx, rotorNy, rotorNz,
                        ref rotorMinY, ref rotorMaxY));
                    rotorTris.Add(AddPartitionVertex(
                        parsed, i2, AstrolabeRotorOriginY,
                        rotorRemap, rotorVx, rotorVy, rotorVz, rotorU, rotorV, rotorNx, rotorNy, rotorNz,
                        ref rotorMinY, ref rotorMaxY));
                }
                else
                {
                    baseTris.Add(AddPartitionVertex(
                        parsed, i0, 0f,
                        baseRemap, baseVx, baseVy, baseVz, baseU, baseV, baseNx, baseNy, baseNz,
                        ref baseMinY, ref baseMaxY));
                    baseTris.Add(AddPartitionVertex(
                        parsed, i1, 0f,
                        baseRemap, baseVx, baseVy, baseVz, baseU, baseV, baseNx, baseNy, baseNz,
                        ref baseMinY, ref baseMaxY));
                    baseTris.Add(AddPartitionVertex(
                        parsed, i2, 0f,
                        baseRemap, baseVx, baseVy, baseVz, baseU, baseV, baseNx, baseNy, baseNz,
                        ref baseMinY, ref baseMaxY));
                }
            }

            if (float.IsInfinity(baseMinY)) baseMinY = 0f;
            if (float.IsInfinity(baseMaxY)) baseMaxY = 0f;
            if (float.IsInfinity(rotorMinY)) rotorMinY = 0f;
            if (float.IsInfinity(rotorMaxY)) rotorMaxY = 0f;

            baseMeshData = new ParsedCustomObjMeshData(
                baseVx.ToArray(),
                baseVy.ToArray(),
                baseVz.ToArray(),
                baseU.ToArray(),
                baseV.ToArray(),
                baseNx.ToArray(),
                baseNy.ToArray(),
                baseNz.ToArray(),
                baseTris.ToArray(),
                parsed.HasUvs,
                parsed.HasNormals,
                baseMinY,
                baseMaxY);

            rotorMeshData = new ParsedCustomObjMeshData(
                rotorVx.ToArray(),
                rotorVy.ToArray(),
                rotorVz.ToArray(),
                rotorU.ToArray(),
                rotorV.ToArray(),
                rotorNx.ToArray(),
                rotorNy.ToArray(),
                rotorNz.ToArray(),
                rotorTris.ToArray(),
                parsed.HasUvs,
                parsed.HasNormals,
                rotorMinY,
                rotorMaxY);
        }

        private static int AddPartitionVertex(
            ParsedCustomObjMeshData parsed,
            int srcIndex,
            float yOffsetToSubtract,
            Dictionary<int, int> remap,
            List<float> dstVx,
            List<float> dstVy,
            List<float> dstVz,
            List<float> dstU,
            List<float> dstV,
            List<float> dstNx,
            List<float> dstNy,
            List<float> dstNz,
            ref float minY,
            ref float maxY)
        {
            if (remap.TryGetValue(srcIndex, out int existing))
            {
                return existing;
            }

            int dstIndex = dstVx.Count;
            remap[srcIndex] = dstIndex;

            float vy = parsed.VerticesY[srcIndex] - yOffsetToSubtract;
            dstVx.Add(parsed.VerticesX[srcIndex]);
            dstVy.Add(vy);
            dstVz.Add(parsed.VerticesZ[srcIndex]);
            dstU.Add(parsed.UvsX[srcIndex]);
            dstV.Add(parsed.UvsY[srcIndex]);
            dstNx.Add(parsed.NormalsX[srcIndex]);
            dstNy.Add(parsed.NormalsY[srcIndex]);
            dstNz.Add(parsed.NormalsZ[srcIndex]);

            if (vy < minY) minY = vy;
            if (vy > maxY) maxY = vy;
            return dstIndex;
        }

        /// <summary>
        /// Creates a zero-ZDO client visual instance of the custom 3D Blood-Oath Runestone.
        /// Raises the base plinth by +0.16m with a grounded stone foundation skirt so all 3 flagstone
        /// steps sit proud above meadow terrain, and attaches a warm crimson-amber bowl light, rising embers,
        /// living rune breathing/verdict animator, and Valheim 1.0 piece-layer Hoverable/Interactable collider.
        /// Returns null on headless servers or if assets fail to load.
        /// </summary>
        public static GameObject? CreateBloodOathStoneInstance(
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            Vector3 raisedPos = new Vector3(
                worldPos.x,
                worldPos.y + BloodOathBaseVerticalOffsetMeters,
                worldPos.z);

            GameObject? go = CreateModelInstance(BloodOathStoneSpec, instanceName, raisedPos, worldRot, parent);
            if (go == null)
            {
                return null;
            }

            int pieceLayer = LayerMask.NameToLayer("piece");
            go.layer = pieceLayer >= 0 ? pieceLayer : 0;

            BoxCollider interactCol = go.AddComponent<BoxCollider>();
            interactCol.isTrigger = false;
            interactCol.center = new Vector3(0f, 1.15f, 0f);
            interactCol.size = new Vector3(1.55f, 2.35f, 1.55f);

            string testerId = ExtractTesterIdFromInstanceName(instanceName);

            TttBloodOathAnimator animator = go.AddComponent<TttBloodOathAnimator>();
            animator.Initialize(testerId, go.GetComponent<MeshRenderer>());

            TttBloodOathInteractable interactable = go.AddComponent<TttBloodOathInteractable>();
            interactable.TesterId = testerId;

            AttachBloodOathFoundationSkirt(go);
            AttachBloodOathClearingApron(go);
            AttachBloodOathBowlVfxAndLight(go);
            return go;
        }

        private static string ExtractTesterIdFromInstanceName(string? instanceName)
        {
            if (string.IsNullOrWhiteSpace(instanceName))
            {
                return string.Empty;
            }

            const string prefix = "ValheimTTT_BloodOathMonolith_";
            if (instanceName!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                instanceName.Length > prefix.Length)
            {
                return instanceName.Substring(prefix.Length);
            }

            return string.Empty;
        }

        /// <summary>
        /// Creates a zero-ZDO client visual instance of the custom 3D wrought-iron standing fire-brazier
        /// with a roaring multi-layer warm orange fire effect + flickering point light atop its bowl.
        /// Returns null on headless servers or if assets fail to load.
        /// </summary>
        public static GameObject? CreateIronTorchBrazierInstance(
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            GameObject? go = CreateModelInstance(IronTorchBrazierSpec, instanceName, worldPos, worldRot, parent);
            if (go == null)
            {
                return null;
            }

            AttachIronBrazierRoaringFire(go);
            return go;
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
        /// Creates a zero-ZDO client visual instance of the custom 3D Detective Brass Astrolabe
        /// with a separately rotating upper celestial ring rotor, living cyan rune breathing animator,
        /// and piece-layer <see cref="TttRunicDivinerInteractable"/> collider.
        /// Falls back cleanly to a single mesh if 0 rotor triangles match.
        /// Returns null on headless servers or if assets fail to load.
        /// </summary>
        public static GameObject? CreateDetectiveAstrolabeInstance(
            string instanceName,
            Vector3 worldPos,
            Quaternion worldRot,
            Transform? parent)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            Material? material = GetOrBuildMaterial(DetectiveAstrolabeSpec);
            if (material == null)
            {
                return null;
            }

            EnsureAstrolabeSplitMeshesBuilt();
            Mesh? baseMesh = _astrolabeBaseMesh;
            Mesh? rotorMesh = _astrolabeRotorMesh;

            GameObject? go;
            Transform? rotorTransform = null;
            MeshRenderer? baseRenderer;
            MeshRenderer? rotorRenderer = null;

            if (baseMesh != null && rotorMesh != null)
            {
                go = new GameObject(string.IsNullOrWhiteSpace(instanceName) ? DetectiveAstrolabeSpec.DefaultInstanceName : instanceName);
                go.hideFlags = HideFlags.HideAndDontSave;
                if (parent != null)
                {
                    go.transform.SetParent(parent, worldPositionStays: false);
                }

                go.transform.position = worldPos;
                go.transform.rotation = worldRot;
                go.transform.localScale = Vector3.one;

                MeshFilter baseMf = go.AddComponent<MeshFilter>();
                baseMf.sharedMesh = baseMesh;

                baseRenderer = go.AddComponent<MeshRenderer>();
                baseRenderer.sharedMaterial = material;
                baseRenderer.shadowCastingMode = ShadowCastingMode.On;
                baseRenderer.receiveShadows = true;

                var rotorGo = new GameObject("AstrolabeCelestialRotor");
                rotorGo.hideFlags = HideFlags.HideAndDontSave;
                rotorGo.transform.SetParent(go.transform, worldPositionStays: false);
                rotorGo.transform.localPosition = new Vector3(0f, AstrolabeRotorOriginY, 0f);
                rotorGo.transform.localRotation = Quaternion.identity;
                rotorGo.transform.localScale = Vector3.one;

                MeshFilter rotorMf = rotorGo.AddComponent<MeshFilter>();
                rotorMf.sharedMesh = rotorMesh;

                rotorRenderer = rotorGo.AddComponent<MeshRenderer>();
                rotorRenderer.sharedMaterial = material;
                rotorRenderer.shadowCastingMode = ShadowCastingMode.On;
                rotorRenderer.receiveShadows = true;

                rotorTransform = rotorGo.transform;
            }
            else
            {
                go = CreateModelInstance(DetectiveAstrolabeSpec, instanceName, worldPos, worldRot, parent);
                if (go == null)
                {
                    return null;
                }

                baseRenderer = go.GetComponent<MeshRenderer>();
            }

            int pieceLayer = LayerMask.NameToLayer("piece");
            go.layer = pieceLayer >= 0 ? pieceLayer : 0;

            BoxCollider col = go.AddComponent<BoxCollider>();
            col.isTrigger = false;
            col.center = new Vector3(0f, 0.72f, 0f);
            col.size = new Vector3(0.95f, 1.45f, 0.95f);

            TttAstrolabeAnimator animator = go.AddComponent<TttAstrolabeAnimator>();
            animator.Initialize(rotorTransform, baseRenderer, rotorRenderer);

            TttRunicDivinerInteractable interactable = go.AddComponent<TttRunicDivinerInteractable>();
            interactable.Initialize(animator);

            return go;
        }

        private static void EnsureAstrolabeSplitMeshesBuilt()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (_astrolabeBaseMesh != null && _astrolabeRotorMesh != null)
            {
                return;
            }

            string? objText = ReadEmbeddedAssetText(DetectiveAstrolabeSpec.ObjFile);
            if (string.IsNullOrWhiteSpace(objText))
            {
                return;
            }

            ParsedCustomObjMeshData parsed = ParseObjText(objText!);
            if (parsed.VertexCount == 0 || parsed.Triangles.Length == 0)
            {
                return;
            }

            PartitionAstrolabeObjTriangles(parsed, out ParsedCustomObjMeshData baseData, out ParsedCustomObjMeshData rotorData);
            if (rotorData.TriangleCount == 0 || baseData.TriangleCount == 0)
            {
                return;
            }

            _astrolabeBaseMesh = BuildUnityMeshFromParsedData(baseData, DetectiveAstrolabeSpec.AssetPrefix + "_BaseMesh");
            _astrolabeRotorMesh = BuildUnityMeshFromParsedData(rotorData, DetectiveAstrolabeSpec.AssetPrefix + "_RotorMesh");
        }

        private static Mesh? BuildUnityMeshFromParsedData(ParsedCustomObjMeshData parsed, string meshName)
        {
            if (GUIManager.IsHeadless() || parsed == null || parsed.VertexCount == 0 || parsed.Triangles.Length == 0)
            {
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
                name = meshName,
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
            return mesh;
        }

        internal static AudioClip? GetOrCreateDivinerChimeClip()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_divinerChimeClip != null)
            {
                return _divinerChimeClip;
            }

            try
            {
                const int sampleRate = 22050;
                const int lengthSamples = 17640; // ~0.8s crystalline astral chime
                var samples = new float[lengthSamples];
                for (int i = 0; i < lengthSamples; i++)
                {
                    float t = i / (float)sampleRate;
                    float env = Mathf.Clamp01(t / 0.02f) * Mathf.Exp(-t * 4.2f);
                    float toneA = Mathf.Sin(2f * Mathf.PI * 783.99f * t) * 0.42f;
                    float toneB = Mathf.Sin(2f * Mathf.PI * 1174.66f * t) * 0.30f;
                    float toneC = Mathf.Sin(2f * Mathf.PI * 1567.98f * t) * 0.18f;
                    samples[i] = Mathf.Clamp((toneA + toneB + toneC) * env, -1f, 1f);
                }

                var clip = AudioClip.Create("ValheimTTT_RunicDivinerChime", lengthSamples, 1, sampleRate, stream: false);
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(samples, 0);
                _divinerChimeClip = clip;
                return _divinerChimeClip;
            }
            catch
            {
                return null;
            }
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

            if (_astrolabeBaseMesh != null)
            {
                UnityEngine.Object.Destroy(_astrolabeBaseMesh);
                _astrolabeBaseMesh = null;
            }

            if (_astrolabeRotorMesh != null)
            {
                UnityEngine.Object.Destroy(_astrolabeRotorMesh);
                _astrolabeRotorMesh = null;
            }

            if (_divinerChimeClip != null)
            {
                UnityEngine.Object.Destroy(_divinerChimeClip);
                _divinerChimeClip = null;
            }

            if (_bloodOathSkirtMesh != null)
            {
                UnityEngine.Object.Destroy(_bloodOathSkirtMesh);
                _bloodOathSkirtMesh = null;
            }

            if (_bloodOathApronMaterial != null)
            {
                UnityEngine.Object.Destroy(_bloodOathApronMaterial);
                _bloodOathApronMaterial = null;
            }

            if (_bloodOathApronAlbedo != null)
            {
                UnityEngine.Object.Destroy(_bloodOathApronAlbedo);
                _bloodOathApronAlbedo = null;
            }

            if (_bloodOathApronNormal != null)
            {
                UnityEngine.Object.Destroy(_bloodOathApronNormal);
                _bloodOathApronNormal = null;
            }

            if (_bloodOathApronMesh != null)
            {
                UnityEngine.Object.Destroy(_bloodOathApronMesh);
                _bloodOathApronMesh = null;
            }

            if (_additiveFlameMaterial != null)
            {
                UnityEngine.Object.Destroy(_additiveFlameMaterial);
                _additiveFlameMaterial = null;
            }

            if (_softEmberMaterial != null)
            {
                UnityEngine.Object.Destroy(_softEmberMaterial);
                _softEmberMaterial = null;
            }

            if (_softFlameGlowTexture != null)
            {
                UnityEngine.Object.Destroy(_softFlameGlowTexture);
                _softFlameGlowTexture = null;
            }
        }

        private static Texture2D? GetOrCreateSoftFlameGlowTexture()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_softFlameGlowTexture != null)
            {
                return _softFlameGlowTexture;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                name = "ValheimTTT_SoftFlameGlowTex",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float falloff = Mathf.Clamp01(1f - r);
                    // Luminous teardrop-soft glow core with zero square clipping
                    float alpha = falloff * falloff * (0.42f + 0.58f * falloff);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            _softFlameGlowTexture = tex;
            return _softFlameGlowTexture;
        }

        private static Material? GetOrCreateParticleMaterial(bool additive)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (additive && _additiveFlameMaterial != null)
            {
                return _additiveFlameMaterial;
            }

            if (!additive && _softEmberMaterial != null)
            {
                return _softEmberMaterial;
            }

            Shader? shader = additive
                ? (Shader.Find("Legacy Shaders/Particles/Additive")
                    ?? Shader.Find("Mobile/Particles/Additive")
                    ?? Shader.Find("Sprites/Default")
                    ?? Shader.Find("Particles/Standard Unlit"))
                : (Shader.Find("Sprites/Default")
                    ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                    ?? Shader.Find("Particles/Standard Unlit"));

            if (shader == null)
            {
                return null;
            }

            Texture2D? glowTex = GetOrCreateSoftFlameGlowTexture();
            var mat = new Material(shader)
            {
                name = additive ? "ValheimTTT_AdditiveFlameMat" : "ValheimTTT_SoftEmberMat",
                hideFlags = HideFlags.HideAndDontSave
            };

            if (glowTex != null)
            {
                mat.mainTexture = glowTex;
                if (mat.HasProperty("_MainTex"))
                {
                    mat.SetTexture("_MainTex", glowTex);
                }
            }

            if (mat.HasProperty("_TintColor"))
            {
                mat.SetColor("_TintColor", Color.white);
            }
            else if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", Color.white);
            }

            if (string.Equals(shader.name, "Particles/Standard Unlit", StringComparison.Ordinal))
            {
                if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", additive ? 4f : 2f);
                if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
                if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
                mat.renderQueue = 3000;
            }

            if (additive)
            {
                _additiveFlameMaterial = mat;
            }
            else
            {
                _softEmberMaterial = mat;
            }

            return mat;
        }

        private static Mesh? GetOrBuildBloodOathSkirtMesh()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_bloodOathSkirtMesh != null)
            {
                return _bloodOathSkirtMesh;
            }

            // Octagonal grounded stone foundation skirt tucked under the lowest plinth step
            // (local Y = +0.02m down to -0.58m, so even with +0.16m plinth elevation it stays grounded -0.42m on slopes).
            const int sides = 8;
            const float topY = 0.02f;
            const float bottomY = -0.58f;
            const float topRadius = 0.99f;
            const float bottomRadius = 1.07f;

            var vertices = new Vector3[sides * 4];
            var normals = new Vector3[sides * 4];
            var uvs = new Vector2[sides * 4];
            var triangles = new int[sides * 6];

            for (int i = 0; i < sides; i++)
            {
                float a0 = (i + 0.5f) * (Mathf.PI * 2f / sides);
                float a1 = (i + 1.5f) * (Mathf.PI * 2f / sides);

                float c0 = Mathf.Cos(a0);
                float s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1);
                float s1 = Mathf.Sin(a1);

                Vector3 tl = new Vector3(c0 * topRadius, topY, s0 * topRadius);
                Vector3 tr = new Vector3(c1 * topRadius, topY, s1 * topRadius);
                Vector3 bl = new Vector3(c0 * bottomRadius, bottomY, s0 * bottomRadius);
                Vector3 br = new Vector3(c1 * bottomRadius, bottomY, s1 * bottomRadius);

                Vector3 faceNormal = Vector3.Cross(tr - tl, bl - tl).normalized;
                if (Vector3.Dot(faceNormal, new Vector3(c0 + c1, 0f, s0 + s1)) < 0f)
                {
                    faceNormal = -faceNormal;
                }

                int vi = i * 4;
                vertices[vi] = tl;
                vertices[vi + 1] = tr;
                vertices[vi + 2] = br;
                vertices[vi + 3] = bl;

                normals[vi] = faceNormal;
                normals[vi + 1] = faceNormal;
                normals[vi + 2] = faceNormal;
                normals[vi + 3] = faceNormal;

                uvs[vi] = new Vector2(0.05f, 0.22f);
                uvs[vi + 1] = new Vector2(0.32f, 0.22f);
                uvs[vi + 2] = new Vector2(0.32f, 0.04f);
                uvs[vi + 3] = new Vector2(0.05f, 0.04f);

                int ti = i * 6;
                // Unity LH clockwise outward winding
                triangles[ti] = vi;
                triangles[ti + 1] = vi + 1;
                triangles[ti + 2] = vi + 2;
                triangles[ti + 3] = vi;
                triangles[ti + 4] = vi + 2;
                triangles[ti + 5] = vi + 3;
            }

            var mesh = new Mesh
            {
                name = "ValheimTTT_BloodOathStone_SkirtMesh",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices,
                normals = normals,
                uv = uvs,
                triangles = triangles
            };
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            _bloodOathSkirtMesh = mesh;
            return _bloodOathSkirtMesh;
        }

        private static void AttachBloodOathFoundationSkirt(GameObject shrineRoot)
        {
            if (GUIManager.IsHeadless() || shrineRoot == null)
            {
                return;
            }

            Mesh? skirtMesh = GetOrBuildBloodOathSkirtMesh();
            Material? shrineMat = GetOrBuildMaterial(BloodOathStoneSpec);
            if (skirtMesh == null || shrineMat == null)
            {
                return;
            }

            var skirtGo = new GameObject("ValheimTTT_BloodOathFoundationSkirt")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            skirtGo.transform.SetParent(shrineRoot.transform, worldPositionStays: false);
            skirtGo.transform.localPosition = Vector3.zero;
            skirtGo.transform.localRotation = Quaternion.identity;
            skirtGo.transform.localScale = Vector3.one;

            MeshFilter mf = skirtGo.AddComponent<MeshFilter>();
            mf.sharedMesh = skirtMesh;

            MeshRenderer mr = skirtGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = shrineMat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
        }

        private static Mesh? GetOrBuildBloodOathApronMesh()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_bloodOathApronMesh != null)
            {
                return _bloodOathApronMesh;
            }

            // Grounded warm damp-earth & mossy cobble clearing apron disc (radius = 2.95m).
            // Positioned at world y = +0.02m at the center and tapers gently downward to world y = -0.08m
            // (local y = -0.10m) at the 2.95m perimeter so it melts seamlessly into the surrounding plaza.
            const int segments = 32;
            float[] ringRadii = { 1.05f, 1.65f, 2.15f, 2.60f, BloodOathClearingApronRadiusMeters };
            float[] ringY = { -0.004f, -0.016f, -0.038f, -0.068f, -0.100f };
            int ringCount = ringRadii.Length;

            int vertexCount = 1 + ringCount * segments;
            var vertices = new Vector3[vertexCount];
            var uvs = new Vector2[vertexCount];
            var triangles = new List<int>(segments * 3 + (ringCount - 1) * segments * 6);

            vertices[0] = new Vector3(0f, 0.0f, 0f);
            uvs[0] = new Vector2(0.5f, 0.5f);

            float invDiameter = 0.5f / BloodOathClearingApronRadiusMeters;
            for (int r = 0; r < ringCount; r++)
            {
                float rad = ringRadii[r];
                float y = ringY[r];
                int ringStart = 1 + r * segments;
                for (int s = 0; s < segments; s++)
                {
                    float angle = (s / (float)segments) * (Mathf.PI * 2f);
                    float x = Mathf.Cos(angle) * rad;
                    float z = Mathf.Sin(angle) * rad;
                    vertices[ringStart + s] = new Vector3(x, y, z);
                    uvs[ringStart + s] = new Vector2(0.5f + x * invDiameter, 0.5f + z * invDiameter);
                }
            }

            // Center fan (Unity LH clockwise when viewed from +Y above)
            for (int s = 0; s < segments; s++)
            {
                int next = (s + 1) % segments;
                triangles.Add(0);
                triangles.Add(1 + next);
                triangles.Add(1 + s);
            }

            // Concentric quad strips
            for (int r = 0; r < ringCount - 1; r++)
            {
                int innerStart = 1 + r * segments;
                int outerStart = 1 + (r + 1) * segments;
                for (int s = 0; s < segments; s++)
                {
                    int next = (s + 1) % segments;
                    int i0 = innerStart + s;
                    int i1 = innerStart + next;
                    int o0 = outerStart + s;
                    int o1 = outerStart + next;

                    triangles.Add(i0);
                    triangles.Add(i1);
                    triangles.Add(o1);

                    triangles.Add(i0);
                    triangles.Add(o1);
                    triangles.Add(o0);
                }
            }

            var mesh = new Mesh
            {
                name = "ValheimTTT_BloodOathClearingApron_Mesh",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices,
                uv = uvs,
                triangles = triangles.ToArray()
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            _bloodOathApronMesh = mesh;
            return _bloodOathApronMesh;
        }

        private static float ApronHash2D(int x, int y)
        {
            int n = x * 374761393 + y * 668265263;
            n = (n ^ (n >> 13)) * 1274126177;
            return ((n ^ (n >> 16)) & 0x7FFFFFFF) / (float)0x7FFFFFFF;
        }

        private static float SampleApronValueNoise(float x, float y)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = x - ix;
            float fy = y - iy;
            float u = fx * fx * (3f - 2f * fx);
            float v = fy * fy * (3f - 2f * fy);

            float a = ApronHash2D(ix, iy);
            float b = ApronHash2D(ix + 1, iy);
            float c = ApronHash2D(ix, iy + 1);
            float d = ApronHash2D(ix + 1, iy + 1);

            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        private static Material? GetOrBuildBloodOathApronMaterial()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_bloodOathApronMaterial != null)
            {
                return _bloodOathApronMaterial;
            }

            const int size = 256;
            var heightField = new float[size * size];
            var albedoPixels = new Color32[size * size];

            // Rich warm damp village earth base (#4B3B2B) with weathered cobbles and natural meadow-moss rim
            const float dirtR = 75f / 255f;
            const float dirtG = 59f / 255f;
            const float dirtB = 43f / 255f;

            const float cobbleR = 92f / 255f;
            const float cobbleG = 84f / 255f;
            const float cobbleB = 73f / 255f;

            const float mossR = 69f / 255f;
            const float mossG = 83f / 255f;
            const float mossB = 46f / 255f;

            for (int y = 0; y < size; y++)
            {
                float ny = ((y + 0.5f) / size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size) * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float angle = Mathf.Atan2(ny, nx);

                    float coarse = SampleApronValueNoise(x * 0.055f + 7.1f, y * 0.055f + 3.4f);
                    float med = SampleApronValueNoise(x * 0.14f + 19.3f, y * 0.14f + 11.7f);
                    float fine = SampleApronValueNoise(x * 0.36f + 41.2f, y * 0.36f + 27.9f);
                    float soilHeight = coarse * 0.50f + med * 0.32f + fine * 0.18f;

                    // Subtle weathered mossy cobble stepping stones scattered in the mid clearing ring
                    float cobbleMask = 0f;
                    if (dist > 0.34f && dist < 0.80f)
                    {
                        float cellNoise = SampleApronValueNoise(x * 0.095f + 53.7f, y * 0.095f + 17.2f);
                        float ringWeight = Mathf.Sin(Mathf.Clamp01((dist - 0.34f) / 0.46f) * Mathf.PI);
                        float rawCobble = (cellNoise - 0.60f) * 3.8f * ringWeight;
                        cobbleMask = Mathf.Clamp01(rawCobble);
                    }

                    // Organic radial moss rim around outer clearing boundary
                    float edgePerturb = (coarse - 0.5f) * 0.14f + Mathf.Sin(angle * 7f) * 0.025f;
                    float rimT = Mathf.Clamp01((dist + edgePerturb - 0.72f) / 0.24f);
                    float innerMossPatch = Mathf.Clamp01((coarse * 0.65f + med * 0.35f - 0.68f) * 3.0f) * 0.35f;
                    float mossMask = Mathf.Clamp01(rimT * 0.92f + innerMossPatch * (1f - cobbleMask * 0.5f));

                    // Subtle damp radial shading around the plinth softening gently outward into plaza earth
                    float dampShade = 0.90f + 0.14f * Mathf.Clamp01(dist * 0.95f) + (soilHeight - 0.5f) * 0.22f;
                    float r = dirtR * dampShade;
                    float g = dirtG * dampShade;
                    float b = dirtB * dampShade;

                    // Blend embedded weathered cobblestones
                    if (cobbleMask > 0.001f)
                    {
                        float stoneVar = 0.86f + fine * 0.24f;
                        r = Mathf.Lerp(r, cobbleR * stoneVar, cobbleMask * 0.78f);
                        g = Mathf.Lerp(g, cobbleG * stoneVar, cobbleMask * 0.78f);
                        b = Mathf.Lerp(b, cobbleB * stoneVar, cobbleMask * 0.78f);
                    }

                    // Blend mossy clearing rim & moss crevices
                    if (mossMask > 0.001f)
                    {
                        float mossVar = 0.82f + med * 0.30f;
                        r = Mathf.Lerp(r, mossR * mossVar, mossMask);
                        g = Mathf.Lerp(g, mossG * mossVar, mossMask);
                        b = Mathf.Lerp(b, mossB * mossVar, mossMask);
                    }

                    heightField[y * size + x] = soilHeight * 0.65f + cobbleMask * 0.35f;
                    albedoPixels[y * size + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                        255);
                }
            }

            var albedoTex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "ValheimTTT_BloodOathClearingApron_Albedo",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Clamp
            };
            albedoTex.SetPixels32(albedoPixels);
            albedoTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);

            // Generate subtle matching normal map for warm firelight micro-relief across earth & cobbles
            var normalPixels = new Color32[size * size];
            const float normalStrength = 2.4f;
            for (int y = 0; y < size; y++)
            {
                int ym = Mathf.Max(0, y - 1);
                int yp = Mathf.Min(size - 1, y + 1);
                for (int x = 0; x < size; x++)
                {
                    int xm = Mathf.Max(0, x - 1);
                    int xp = Mathf.Min(size - 1, x + 1);
                    float dx = (heightField[y * size + xp] - heightField[y * size + xm]) * normalStrength;
                    float dy = (heightField[yp * size + x] - heightField[ym * size + x]) * normalStrength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    normalPixels[y * size + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            var normalTex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: true)
            {
                name = "ValheimTTT_BloodOathClearingApron_Normal",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Clamp
            };
            normalTex.SetPixels32(normalPixels);
            normalTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);

            Material? mat = CloneValheimPieceMaterial(BloodOathStoneSpec.DonorPrefabs);
            if (mat == null)
            {
                UnityEngine.Object.Destroy(albedoTex);
                UnityEngine.Object.Destroy(normalTex);
                return null;
            }

            mat.name = "ValheimTTT_BloodOathClearingApron_Mat";
            mat.hideFlags = HideFlags.HideAndDontSave;

            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", albedoTex);
                mat.SetTextureScale("_MainTex", Vector2.one);
                mat.SetTextureOffset("_MainTex", Vector2.zero);
            }
            if (mat.HasProperty("_MainTex_ST")) mat.SetVector("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f));
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_MetalTex")) mat.SetTexture("_MetalTex", null);
            if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", null);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.14f);
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
                if (mat.HasProperty("_BumpMap_ST")) mat.SetVector("_BumpMap_ST", new Vector4(1f, 1f, 0f, 0f));
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.85f);
            if (mat.HasProperty("_RippleDistance")) mat.SetFloat("_RippleDistance", 0f);
            if (mat.HasProperty("_ValueNoise")) mat.SetFloat("_ValueNoise", 0f);
            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", null);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
            mat.DisableKeyword("_EMISSION");

            _bloodOathApronAlbedo = albedoTex;
            _bloodOathApronNormal = normalTex;
            _bloodOathApronMaterial = mat;
            return _bloodOathApronMaterial;
        }

        private static void AttachBloodOathClearingApron(GameObject shrineRoot)
        {
            if (GUIManager.IsHeadless() || shrineRoot == null)
            {
                return;
            }

            Mesh? apronMesh = GetOrBuildBloodOathApronMesh();
            Material? apronMat = GetOrBuildBloodOathApronMaterial();
            if (apronMesh == null || apronMat == null)
            {
                return;
            }

            var apronGo = new GameObject("ValheimTTT_BloodOathClearingApron")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            apronGo.transform.SetParent(shrineRoot.transform, worldPositionStays: false);
            // Shrine root is elevated by +BloodOathBaseVerticalOffsetMeters (+0.16m), so localY = -0.14m places
            // the packed-earth clearing apron cleanly at world y = +0.02m right under the 3-step monolith plinth.
            apronGo.transform.localPosition = new Vector3(
                0f,
                BloodOathClearingApronWorldYOffsetMeters - BloodOathBaseVerticalOffsetMeters,
                0f);
            apronGo.transform.localRotation = Quaternion.identity;
            apronGo.transform.localScale = Vector3.one;

            MeshFilter mf = apronGo.AddComponent<MeshFilter>();
            mf.sharedMesh = apronMesh;

            MeshRenderer mr = apronGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = apronMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        private static void AttachBloodOathBowlVfxAndLight(GameObject shrineRoot)
        {
            if (GUIManager.IsHeadless() || shrineRoot == null)
            {
                return;
            }

            // Warm crimson-amber PointLight (#FF3B1A, intensity = 1.65f, range = 5.2f) at the offering bowl
            var bowlLightGo = new GameObject("BloodOathBowlLight")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            bowlLightGo.transform.SetParent(shrineRoot.transform, worldPositionStays: false);
            bowlLightGo.transform.localPosition = new Vector3(0f, 0.86f, 0.48f);

            Light bowlLight = bowlLightGo.AddComponent<Light>();
            bowlLight.type = LightType.Point;
            bowlLight.color = new Color(1.0f, 59f / 255f, 26f / 255f); // #FF3B1A
            bowlLight.intensity = 1.65f;
            bowlLight.range = 5.2f;
            bowlLight.shadows = LightShadows.None;

            TttModelLightFlicker flicker = bowlLightGo.AddComponent<TttModelLightFlicker>();
            flicker.TargetLight = bowlLight;
            flicker.BaseIntensity = 1.65f;
            flicker.Amplitude = 0.14f;
            flicker.Speed = 3.1f;
            flicker.PhaseOffset = (shrineRoot.transform.position.x * 0.13f + shrineRoot.transform.position.z * 0.17f);

            // Warm crimson face-wash PointLight (#FF3318, intensity = 1.45f, range = 3.8f) mounted 0.85m
            // in front of the +Z carved rune face so the chiseled runes, knotwork border, and offering bowl
            // catch crisp warm crimson light even under sunlit Meadows skies.
            var faceWashLightGo = new GameObject("BloodOathRuneFaceLight")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            faceWashLightGo.transform.SetParent(shrineRoot.transform, worldPositionStays: false);
            faceWashLightGo.transform.localPosition = new Vector3(0f, 1.55f, 0.85f);

            Light faceWashLight = faceWashLightGo.AddComponent<Light>();
            faceWashLight.type = LightType.Point;
            faceWashLight.color = new Color(1.0f, 51f / 255f, 24f / 255f); // #FF3318
            faceWashLight.intensity = 1.45f;
            faceWashLight.range = 3.8f;
            faceWashLight.shadows = LightShadows.None;

            // Subtle rising crimson ember particles from the offering bowl (leaves runes 100% unobstructed)
            var emberGo = new GameObject("BloodOathBowlEmbers")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            emberGo.transform.SetParent(shrineRoot.transform, worldPositionStays: false);
            emberGo.transform.localPosition = new Vector3(0f, 0.78f, 0.45f);

            var ps = emberGo.AddComponent<ParticleSystem>();
            ps.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = true;
            main.duration = 2.4f;
            main.loop = true;
            main.prewarm = true;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 1.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.10f, 0.28f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.032f, 0.068f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.26f, 0.13f, 0.92f),
                new Color(1.0f, 0.56f, 0.18f, 0.78f));
            main.gravityModifier = -0.09f;
            main.maxParticles = 20;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 8.5f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.13f;

            ConfigureParticleVisuals(ps, emberGo, additive: true, endSizeScale: 0.15f, useFlameColorRamp: false);
            ps.Play(withChildren: true);
        }

        private static void AttachIronBrazierRoaringFire(GameObject brazierRoot)
        {
            if (GUIManager.IsHeadless() || brazierRoot == null)
            {
                return;
            }

            // Layer 1: Tall, rich alpha-blended warm orange-amber outer flame tongue above the iron bowl rim (y = 1.96m)
            // Alpha-blended so the roaring flame reads boldly even against sunlit Meadows sky & foliage.
            var outerFlameGo = new GameObject("IronBrazierRoaringFlameOuter")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            outerFlameGo.transform.SetParent(brazierRoot.transform, worldPositionStays: false);
            outerFlameGo.transform.localPosition = new Vector3(0f, 1.96f, 0f);

            var outerPs = outerFlameGo.AddComponent<ParticleSystem>();
            outerPs.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var outerMain = outerPs.main;
            outerMain.playOnAwake = true;
            outerMain.duration = 1.4f;
            outerMain.loop = true;
            outerMain.prewarm = true;
            outerMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            outerMain.simulationSpace = ParticleSystemSimulationSpace.Local;
            outerMain.startLifetime = new ParticleSystem.MinMaxCurve(0.42f, 0.76f);
            outerMain.startSpeed = new ParticleSystem.MinMaxCurve(0.65f, 1.25f);
            outerMain.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.54f);
            outerMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.56f, 0.10f, 0.96f),
                new Color(1.0f, 0.26f, 0.04f, 0.88f));
            outerMain.gravityModifier = -0.38f;
            outerMain.maxParticles = 48;

            var outerEm = outerPs.emission;
            outerEm.enabled = true;
            outerEm.rateOverTime = 34f;

            var outerShape = outerPs.shape;
            outerShape.enabled = true;
            outerShape.shapeType = ParticleSystemShapeType.Cone;
            outerShape.angle = 11f;
            outerShape.radius = 0.085f;
            outerShape.rotation = new Vector3(-90f, 0f, 0f);

            ConfigureParticleVisuals(outerPs, outerFlameGo, additive: false, endSizeScale: 0.14f, useFlameColorRamp: true);
            outerPs.Play(withChildren: true);

            // Layer 2: Bright incandescent golden-amber inner flame core (additive)
            var coreFlameGo = new GameObject("IronBrazierRoaringFlameCore")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            coreFlameGo.transform.SetParent(brazierRoot.transform, worldPositionStays: false);
            coreFlameGo.transform.localPosition = new Vector3(0f, 1.95f, 0f);

            var corePs = coreFlameGo.AddComponent<ParticleSystem>();
            corePs.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var coreMain = corePs.main;
            coreMain.playOnAwake = true;
            coreMain.duration = 1.1f;
            coreMain.loop = true;
            coreMain.prewarm = true;
            coreMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            coreMain.simulationSpace = ParticleSystemSimulationSpace.Local;
            coreMain.startLifetime = new ParticleSystem.MinMaxCurve(0.24f, 0.44f);
            coreMain.startSpeed = new ParticleSystem.MinMaxCurve(0.38f, 0.74f);
            coreMain.startSize = new ParticleSystem.MinMaxCurve(0.20f, 0.34f);
            coreMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.93f, 0.50f, 0.98f),
                new Color(1.0f, 0.66f, 0.16f, 0.90f));
            coreMain.gravityModifier = -0.28f;
            coreMain.maxParticles = 32;

            var coreEm = corePs.emission;
            coreEm.enabled = true;
            coreEm.rateOverTime = 26f;

            var coreShape = corePs.shape;
            coreShape.enabled = true;
            coreShape.shapeType = ParticleSystemShapeType.Cone;
            coreShape.angle = 8f;
            coreShape.radius = 0.055f;
            coreShape.rotation = new Vector3(-90f, 0f, 0f);

            ConfigureParticleVisuals(corePs, coreFlameGo, additive: true, endSizeScale: 0.12f, useFlameColorRamp: false);
            corePs.Play(withChildren: true);

            // Layer 3: Rising warm glowing embers drifting high above the flame
            var emberGo = new GameObject("IronBrazierRisingEmbers")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            emberGo.transform.SetParent(brazierRoot.transform, worldPositionStays: false);
            emberGo.transform.localPosition = new Vector3(0f, 2.02f, 0f);

            var emberPs = emberGo.AddComponent<ParticleSystem>();
            emberPs.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var emberMain = emberPs.main;
            emberMain.playOnAwake = true;
            emberMain.duration = 2.0f;
            emberMain.loop = true;
            emberMain.prewarm = true;
            emberMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            emberMain.simulationSpace = ParticleSystemSimulationSpace.Local;
            emberMain.startLifetime = new ParticleSystem.MinMaxCurve(0.90f, 1.75f);
            emberMain.startSpeed = new ParticleSystem.MinMaxCurve(0.55f, 1.15f);
            emberMain.startSize = new ParticleSystem.MinMaxCurve(0.032f, 0.068f);
            emberMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.80f, 0.28f, 0.96f),
                new Color(1.0f, 0.36f, 0.08f, 0.86f));
            emberMain.gravityModifier = -0.16f;
            emberMain.maxParticles = 28;

            var emberEm = emberPs.emission;
            emberEm.enabled = true;
            emberEm.rateOverTime = 16f;

            var emberShape = emberPs.shape;
            emberShape.enabled = true;
            emberShape.shapeType = ParticleSystemShapeType.Cone;
            emberShape.angle = 22f;
            emberShape.radius = 0.10f;
            emberShape.rotation = new Vector3(-90f, 0f, 0f);

            ConfigureParticleVisuals(emberPs, emberGo, additive: true, endSizeScale: 0.18f, useFlameColorRamp: false);
            emberPs.Play(withChildren: true);

            // Rich warm ember-orange PointLight (#FF6B1E, intensity = 2.1f, range = 7.2f) — casts firelight without radioactive yellow grass
            var lightGo = new GameObject("IronBrazierPointLight")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            lightGo.transform.SetParent(brazierRoot.transform, worldPositionStays: false);
            lightGo.transform.localPosition = new Vector3(0f, 2.12f, 0f);

            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1.0f, 107f / 255f, 30f / 255f); // #FF6B1E
            light.intensity = 2.1f;
            light.range = 7.2f;
            light.shadows = LightShadows.None;

            TttModelLightFlicker flicker = lightGo.AddComponent<TttModelLightFlicker>();
            flicker.TargetLight = light;
            flicker.BaseIntensity = 2.1f;
            flicker.Amplitude = 0.22f;
            flicker.Speed = 6.8f;
            flicker.PhaseOffset = (brazierRoot.transform.position.x * 0.41f + brazierRoot.transform.position.z * 0.29f);
        }

        private static void ConfigureParticleVisuals(
            ParticleSystem ps,
            GameObject target,
            bool additive,
            float endSizeScale,
            bool useFlameColorRamp)
        {
            var sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = useFlameColorRamp
                ? new ParticleSystem.MinMaxCurve(
                    1f,
                    new AnimationCurve(
                        new Keyframe(0f, 0.82f),
                        new Keyframe(0.22f, 1.05f),
                        new Keyframe(1f, endSizeScale)))
                : new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, endSizeScale));

            var colorOverLifetime = ps.colorOverLifetime;
            colorOverLifetime.enabled = true;
            var grad = new Gradient();
            if (useFlameColorRamp)
            {
                grad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(new Color(1.0f, 0.88f, 0.48f), 0f),
                        new GradientColorKey(new Color(1.0f, 0.56f, 0.14f), 0.36f),
                        new GradientColorKey(new Color(0.92f, 0.22f, 0.04f), 0.78f),
                        new GradientColorKey(new Color(0.45f, 0.08f, 0.02f), 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0f, 0f),
                        new GradientAlphaKey(0.96f, 0.12f),
                        new GradientAlphaKey(0.84f, 0.58f),
                        new GradientAlphaKey(0f, 1f)
                    });
            }
            else
            {
                grad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(Color.white, 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0f, 0f),
                        new GradientAlphaKey(1f, 0.14f),
                        new GradientAlphaKey(0.82f, 0.62f),
                        new GradientAlphaKey(0f, 1f)
                    });
            }
            colorOverLifetime.color = new ParticleSystem.MinMaxGradient(grad);

            Material? mat = GetOrCreateParticleMaterial(additive);
            ParticleSystemRenderer? renderer = target.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                if (mat != null)
                {
                    renderer.sharedMaterial = mat;
                }
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                renderer.sortingFudge = -0.25f;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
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
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Repeat
            };

            if (!ImageConversion.LoadImage(tex, pngBytes, markNonReadable: false))
            {
                UnityEngine.Object.Destroy(tex);
                Jotunn.Logger.LogWarning($"[ValheimTTT] ImageConversion.LoadImage failed for '{fileName}'.");
                return null;
            }

            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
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

            if (cache.Emission != null)
            {
                if (mat.HasProperty("_EmissionMap"))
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
                    Color hdrEmission = new Color(
                        spec.EmissionR * spec.EmissionIntensity,
                        spec.EmissionG * spec.EmissionIntensity,
                        spec.EmissionB * spec.EmissionIntensity,
                        1.0f);
                    mat.SetColor("_EmissionColor", hdrEmission);
                }

                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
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

    /// <summary>
    /// Drives continuous celestial spin, gentle precession wobble, cyan rune breathing,
    /// 4.0m local-player proximity highlight, and [E] attune spin surge on the Detective Brass Astrolabe.
    /// Zero ZDO writes; uses MaterialPropertyBlock exclusively.
    /// </summary>
    public sealed class TttAstrolabeAnimator : MonoBehaviour
    {
        public const float IdleYawDegreesPerSecond = 28.0f;
        public const float SurgeYawDegreesPerSecond = 140.0f;
        public const float PrecessionWobbleDegrees = 7.0f;
        public const float SurgeDurationSeconds = 4.5f;
        public const float ProximityHighlightRadiusMeters = 4.0f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color BaseCyanEmission = new Color(0.26f * 1.9f, 0.84f * 1.9f, 1.0f * 1.9f, 1.0f);

        private Transform? _rotorTransform;
        private MeshRenderer? _baseRenderer;
        private MeshRenderer? _rotorRenderer;
        private MaterialPropertyBlock? _mpb;
        private float _yawDegrees;
        private float _surgeRemainingSeconds;
        private float _phaseOffset;

        public bool IsSurging => _surgeRemainingSeconds > 0f;

        public void Initialize(Transform? rotorTransform, MeshRenderer? baseRenderer, MeshRenderer? rotorRenderer)
        {
            _rotorTransform = rotorTransform;
            _baseRenderer = baseRenderer;
            _rotorRenderer = rotorRenderer;
            _phaseOffset = (transform.position.x * 0.27f + transform.position.z * 0.31f);
            if (!GUIManager.IsHeadless())
            {
                _mpb = new MaterialPropertyBlock();
            }
        }

        public void TriggerPulse()
        {
            _surgeRemainingSeconds = SurgeDurationSeconds;
        }

        private void Update()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float dt = Time.deltaTime;
            float t = Time.unscaledTime + _phaseOffset;

            float surgeFactor = 0f;
            if (_surgeRemainingSeconds > 0f)
            {
                _surgeRemainingSeconds = Mathf.Max(0f, _surgeRemainingSeconds - dt);
                surgeFactor = Mathf.Clamp01(_surgeRemainingSeconds / SurgeDurationSeconds);
            }

            float spinSpeed = _surgeRemainingSeconds > 0f
                ? Mathf.Lerp(IdleYawDegreesPerSecond, SurgeYawDegreesPerSecond, Mathf.Clamp01(surgeFactor * 1.35f))
                : IdleYawDegreesPerSecond;

            _yawDegrees = (_yawDegrees + spinSpeed * dt) % 360f;

            if (_rotorTransform != null)
            {
                float wobbleX = Mathf.Sin(t * 0.92f) * PrecessionWobbleDegrees;
                float wobbleZ = Mathf.Cos(t * 0.74f) * PrecessionWobbleDegrees;
                _rotorTransform.localRotation = Quaternion.Euler(wobbleX, _yawDegrees, wobbleZ);
            }

            bool playerNear = false;
            Player? local = Player.m_localPlayer;
            if (local != null && !local.IsDead())
            {
                float proxSq = ProximityHighlightRadiusMeters * ProximityHighlightRadiusMeters;
                playerNear = (local.transform.position - transform.position).sqrMagnitude <= proxSq;
            }

            float breathe = 0.92f + 0.16f * Mathf.Sin(t * 2.1f);
            float proxBoost = playerNear ? 1.38f : 1.0f;
            float surgeBoost = _surgeRemainingSeconds > 0f ? (1.0f + 1.15f * surgeFactor) : 1.0f;
            Color targetEmission = BaseCyanEmission * (breathe * proxBoost * surgeBoost);

            ApplyEmissionColor(targetEmission);
        }

        private void ApplyEmissionColor(Color emissionColor)
        {
            if (_mpb == null)
            {
                return;
            }

            if (_baseRenderer != null)
            {
                _baseRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, emissionColor);
                _baseRenderer.SetPropertyBlock(_mpb);
            }

            if (_rotorRenderer != null)
            {
                _rotorRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, emissionColor);
                _rotorRenderer.SetPropertyBlock(_mpb);
            }
        }
    }

    /// <summary>
    /// Valheim 1.0 3-method Hoverable + Interactable for the Detective Brass Astrolabe ("Runic Diviner").
    /// Triggers the celestial spin surge, plays a localized chime, and displays a brief local HUD direction
    /// hint toward the nearest unsearched corpse (15s local cooldown, zero ZDO writes).
    /// </summary>
    public sealed class TttRunicDivinerInteractable : MonoBehaviour, Hoverable, Interactable
    {
        public const float AttuneCooldownSeconds = 15.0f;

        private TttAstrolabeAnimator? _animator;
        private AudioSource? _audioSource;
        private float _nextAttuneTime;

        public void Initialize(TttAstrolabeAnimator? animator)
        {
            _animator = animator;
            if (!GUIManager.IsHeadless())
            {
                _audioSource = gameObject.GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 1.0f;
                _audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
                _audioSource.minDistance = 2.0f;
                _audioSource.maxDistance = 20.0f;
                _audioSource.playOnAwake = false;
                _audioSource.loop = false;
            }
        }

        public string GetHoverName() => "Runic Diviner";

        public string GetHoverText()
        {
            string raw = TttInteractableTextFormatter.FormatRunicDivinerHoverText();
            return Localization.instance != null
                ? Localization.instance.Localize(raw)
                : TttInteractableTextFormatter.LocalizeHoverKeyFallback(raw);
        }

        public float GetHoverOffset() => 0.50f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player != Player.m_localPlayer || player.IsDead())
            {
                return false;
            }

            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending)
            {
                return false;
            }

            float now = Time.unscaledTime;
            if (now < _nextAttuneTime)
            {
                int remaining = Mathf.Max(1, Mathf.CeilToInt(_nextAttuneTime - now));
                TttHudOverlay.NotifyToast($"Runic Diviner recharging ({remaining}s)...", 2.2f);
                return true;
            }

            _nextAttuneTime = now + AttuneCooldownSeconds;
            _animator?.TriggerPulse();

            if (!GUIManager.IsHeadless() && _audioSource != null)
            {
                AudioClip? chime = TttCustomModelBuilder.GetOrCreateDivinerChimeClip();
                if (chime != null)
                {
                    _audioSource.PlayOneShot(chime, 0.72f);
                }
            }

            TttCorpseComponent? nearestUnsearched = null;
            float bestDistSq = float.MaxValue;
            Vector3 origin = player.transform.position;
            List<TttCorpseComponent> corpses = TttCorpseComponent.ActiveCorpses;
            for (int i = corpses.Count - 1; i >= 0; i--)
            {
                TttCorpseComponent? c = corpses[i];
                if (c == null || c.IsConfirmed)
                {
                    continue;
                }

                float dSq = (c.transform.position - origin).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearestUnsearched = c;
                }
            }

            if (nearestUnsearched != null)
            {
                Vector3 delta = nearestUnsearched.transform.position - origin;
                float dist = Mathf.Sqrt(bestDistSq);
                string dirLabel = FormatCardinalDirection(delta.x, delta.z);
                TttHudOverlay.NotifyToast($"Runic Diviner: Unsearched body sensed ~{Mathf.RoundToInt(dist)}m {dirLabel}!", 4.0f);
            }
            else
            {
                TttHudOverlay.NotifyToast("Runic Diviner attuned — no unsearched bodies sensed nearby.", 3.2f);
            }

            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        internal static string FormatCardinalDirection(float dx, float dz)
        {
            if (dx * dx + dz * dz < 0.01f)
            {
                return "right beside you";
            }

            double deg = Math.Atan2(dx, dz) * (180.0 / Math.PI);
            if (deg < 0.0) deg += 360.0;
            int sector = (int)Math.Round(deg / 45.0) % 8;
            return sector switch
            {
                0 => "North",
                1 => "North-East",
                2 => "East",
                3 => "South-East",
                4 => "South",
                5 => "South-West",
                6 => "West",
                _ => "North-West"
            };
        }
    }

    /// <summary>
    /// Living rune emission animator for the Blood-Oath Runestone:
    /// idle crimson breathing (0.88x..1.18x), 4.5m local-player proximity wakeup (1.55x),
    /// 3.5s charging amber surge on scan start, and 8.0s sapphire Innocent / crimson Traitor verdict shift.
    /// Zero ZDO writes; uses MaterialPropertyBlock exclusively.
    /// </summary>
    public sealed class TttBloodOathAnimator : MonoBehaviour
    {
        public const float IdleBreathMin = 0.88f;
        public const float IdleBreathMax = 1.18f;
        public const float ProximityRadiusMeters = 4.5f;
        public const float ProximityMultiplier = 1.55f;
        public const float ChargingDurationSeconds = 3.5f;
        public const float VerdictDurationSeconds = 8.0f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color IdleCrimsonEmission = new Color(2.45f, 0.22f, 0.08f, 1.0f);
        private static readonly Color ChargingAmberEmission = new Color(2.85f, 1.65f, 0.20f, 1.0f);
        private static readonly Color VerdictInnocentSapphire = new Color(0.28f, 1.45f, 3.10f, 1.0f);
        private static readonly Color VerdictTraitorCrimson = new Color(3.40f, 0.16f, 0.12f, 1.0f);

        private static readonly List<TttBloodOathAnimator> ActiveAnimators = new List<TttBloodOathAnimator>();

        private string _testerId = string.Empty;
        private MeshRenderer? _renderer;
        private MaterialPropertyBlock? _mpb;
        private float _phaseOffset;
        private float _chargingEndsAt;
        private float _verdictEndsAt;
        private bool _verdictIsTraitor;

        public string TesterId => _testerId;

        public void Initialize(string testerId, MeshRenderer? renderer)
        {
            _testerId = testerId ?? string.Empty;
            _renderer = renderer;
            _phaseOffset = (transform.position.x * 0.19f + transform.position.z * 0.23f);
            if (!GUIManager.IsHeadless())
            {
                _mpb = new MaterialPropertyBlock();
            }
        }

        private void OnEnable()
        {
            if (!ActiveAnimators.Contains(this))
            {
                ActiveAnimators.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveAnimators.Remove(this);
        }

        private void OnDestroy()
        {
            ActiveAnimators.Remove(this);
        }

        public static void NotifyScanStartedAll(string? testerId)
        {
            for (int i = ActiveAnimators.Count - 1; i >= 0; i--)
            {
                TttBloodOathAnimator? anim = ActiveAnimators[i];
                if (anim == null)
                {
                    ActiveAnimators.RemoveAt(i);
                    continue;
                }

                if (anim.MatchesTesterId(testerId))
                {
                    anim.BeginChargingSurge();
                }
            }
        }

        public static void NotifyTesterResultAll(string? testerId, bool isTraitor)
        {
            for (int i = ActiveAnimators.Count - 1; i >= 0; i--)
            {
                TttBloodOathAnimator? anim = ActiveAnimators[i];
                if (anim == null)
                {
                    ActiveAnimators.RemoveAt(i);
                    continue;
                }

                if (anim.MatchesTesterId(testerId))
                {
                    anim.ApplyVerdictShift(isTraitor);
                }
            }
        }

        public void BeginChargingSurge()
        {
            _verdictEndsAt = 0f;
            _chargingEndsAt = Time.unscaledTime + ChargingDurationSeconds;
        }

        public void ApplyVerdictShift(bool isTraitor)
        {
            _chargingEndsAt = 0f;
            _verdictIsTraitor = isTraitor;
            _verdictEndsAt = Time.unscaledTime + VerdictDurationSeconds;
        }

        private bool MatchesTesterId(string? testerId)
        {
            return string.IsNullOrWhiteSpace(testerId) ||
                   string.IsNullOrWhiteSpace(_testerId) ||
                   string.Equals(_testerId, testerId, StringComparison.OrdinalIgnoreCase);
        }

        private void Update()
        {
            if (GUIManager.IsHeadless() || _renderer == null || _mpb == null)
            {
                return;
            }

            float now = Time.unscaledTime;
            float t = now + _phaseOffset;
            Color targetColor;

            if (now < _verdictEndsAt)
            {
                float verdictPulse = 0.94f + 0.14f * Mathf.Sin(t * 4.5f);
                Color baseVerdict = _verdictIsTraitor ? VerdictTraitorCrimson : VerdictInnocentSapphire;
                targetColor = baseVerdict * verdictPulse;
            }
            else if (now < _chargingEndsAt)
            {
                float chargePulse = 0.85f + 0.45f * Mathf.Abs(Mathf.Sin(t * 7.5f));
                targetColor = ChargingAmberEmission * chargePulse;
            }
            else
            {
                float wave01 = 0.5f + 0.5f * Mathf.Sin(t * 1.85f);
                float breathMult = Mathf.Lerp(IdleBreathMin, IdleBreathMax, wave01);

                bool playerNear = false;
                Player? local = Player.m_localPlayer;
                if (local != null && !local.IsDead())
                {
                    float proxSq = ProximityRadiusMeters * ProximityRadiusMeters;
                    playerNear = (local.transform.position - transform.position).sqrMagnitude <= proxSq;
                }

                float totalMult = playerNear ? breathMult * ProximityMultiplier : breathMult;
                targetColor = IdleCrimsonEmission * totalMult;
            }

            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(EmissionColorId, targetColor);
            _renderer.SetPropertyBlock(_mpb);
        }
    }

    /// <summary>
    /// Pure-C# formatting helpers for interactive Blood-Oath Runestone, Dvergr Tester, and Runic Diviner UI copy.
    /// Zero Unity or assembly_valheim references so net8.0 unit tests can verify directly.
    /// </summary>
    public static class TttInteractableTextFormatter
    {
        public static string FormatTesterStatusRichLabel(bool isScanning, float cooldownRemainingSeconds)
        {
            if (isScanning)
            {
                return "<color=#FFC844>SCANNING...</color>";
            }

            if (cooldownRemainingSeconds > 0.5f)
            {
                int sec = Math.Max(1, (int)Math.Ceiling(cooldownRemainingSeconds));
                return $"<color=#CCCCCC>COOLDOWN {sec}s</color>";
            }

            return "<color=#66FF88>READY</color>";
        }

        public static string FormatBloodOathHoverText(string statusText, int occupantsInRing)
        {
            int clampedOcc = occupantsInRing < 0 ? 0 : occupantsInRing;
            string occLabel = clampedOcc <= 1 ? $"{clampedOcc}/1 Viking in Ring" : $"{clampedOcc}/1 Vikings in Ring";
            return $"Blood-Oath Runestone — {statusText} ({occLabel})\n[<color=yellow><b>$KEY_Use</b></color>] Test Loyalty (Blue = Innocent, Red = Traitor)";
        }

        public static string FormatRunicDivinerHoverText()
        {
            return "Runic Diviner\n[<color=yellow><b>$KEY_Use</b></color>] Attune Diviner — Sense Unsearched Bodies & Aura";
        }

        public static string LocalizeHoverKeyFallback(string raw)
        {
            return string.IsNullOrEmpty(raw) ? string.Empty : raw.Replace("$KEY_Use", "E");
        }

        public static string FormatTesterProximityPrompt(
            bool useBloodOathVenueName,
            bool isScanning,
            float cooldownRemainingSeconds,
            int occupantsInRing)
        {
            string title = useBloodOathVenueName ? "Blood-Oath Runestone" : "Dvergr Traitor Tester";
            string status = isScanning
                ? "SCANNING..."
                : (cooldownRemainingSeconds > 0.5f
                    ? $"COOLDOWN {Math.Max(1, (int)Math.Ceiling(cooldownRemainingSeconds))}s"
                    : "READY");
            int occ = Math.Max(0, occupantsInRing);
            string occText = occ <= 1 ? $"{occ}/1 Viking in Ring" : $"{occ}/1 Vikings in Ring";
            return $"[E] {title} — {status} ({occText}) | Blue = Innocent, Red = Traitor";
        }
    }

    /// <summary>
    /// Valheim 1.0 3-method Hoverable + Interactable for the Blood-Oath Runestone traitor tester.
    /// Displays live status (READY / SCANNING... / COOLDOWN Xs), occupant count, and triggers the tester on [E].
    /// </summary>
    public sealed class TttBloodOathInteractable : MonoBehaviour, Hoverable, Interactable
    {
        public string TesterId { get; set; } = string.Empty;

        public string GetHoverName() => "Blood-Oath Runestone";

        public string GetHoverText()
        {
            FgdEntityRuntime.GetTesterLiveStatusSummary(
                transform.position,
                TesterId,
                out string statusText,
                out int occupants);
            string raw = TttInteractableTextFormatter.FormatBloodOathHoverText(statusText, occupants);
            return Localization.instance != null
                ? Localization.instance.Localize(raw)
                : TttInteractableTextFormatter.LocalizeHoverKeyFallback(raw);
        }

        public float GetHoverOffset() => 0.55f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player != Player.m_localPlayer || player.IsDead())
            {
                return false;
            }

            return FgdEntityRuntime.TryTriggerNearestTesterLocal();
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }
}
