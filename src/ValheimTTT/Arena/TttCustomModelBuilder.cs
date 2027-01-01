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
    /// Zero-ZDO custom 3D model loader for embedded ValheimTTT assets (e.g. ttt_blood_oath_stone).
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

        private static Mesh? _cachedBloodOathMesh;
        private static Texture2D? _cachedBloodOathAlbedo;
        private static Texture2D? _cachedBloodOathNormal;
        private static Texture2D? _cachedBloodOathEmission;
        private static Material? _cachedBloodOathMaterial;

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
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            Mesh? mesh = GetOrBuildBloodOathMesh();
            if (mesh == null)
            {
                return null;
            }

            Material? material = GetOrBuildBloodOathMaterial();
            if (material == null)
            {
                return null;
            }

            var go = new GameObject(string.IsNullOrWhiteSpace(instanceName) ? "ValheimTTT_BloodOathStone" : instanceName);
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
                return;
            }

            if (_cachedBloodOathMaterial != null)
            {
                UnityEngine.Object.Destroy(_cachedBloodOathMaterial);
                _cachedBloodOathMaterial = null;
            }

            if (_cachedBloodOathAlbedo != null)
            {
                UnityEngine.Object.Destroy(_cachedBloodOathAlbedo);
                _cachedBloodOathAlbedo = null;
            }

            if (_cachedBloodOathNormal != null)
            {
                UnityEngine.Object.Destroy(_cachedBloodOathNormal);
                _cachedBloodOathNormal = null;
            }

            if (_cachedBloodOathEmission != null)
            {
                UnityEngine.Object.Destroy(_cachedBloodOathEmission);
                _cachedBloodOathEmission = null;
            }

            if (_cachedBloodOathMesh != null)
            {
                UnityEngine.Object.Destroy(_cachedBloodOathMesh);
                _cachedBloodOathMesh = null;
            }
        }

        private static Mesh? GetOrBuildBloodOathMesh()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_cachedBloodOathMesh != null)
            {
                return _cachedBloodOathMesh;
            }

            string? objText = ReadEmbeddedAssetText(BloodOathStoneObjFile);
            if (string.IsNullOrWhiteSpace(objText))
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Missing embedded custom model '{BloodOathStoneObjFile}'.");
                return null;
            }

            ParsedCustomObjMeshData parsed = ParseObjText(objText!);
            if (parsed.VertexCount == 0 || parsed.Triangles.Length == 0)
            {
                Jotunn.Logger.LogWarning($"[ValheimTTT] Parsed empty mesh for '{BloodOathStoneObjFile}'.");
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
                name = "ValheimTTT_BloodOathStone_Mesh",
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

            _cachedBloodOathMesh = mesh;
            return _cachedBloodOathMesh;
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

        private static Material? GetOrBuildBloodOathMaterial()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (_cachedBloodOathMaterial != null)
            {
                return _cachedBloodOathMaterial;
            }

            if (_cachedBloodOathAlbedo == null)
            {
                _cachedBloodOathAlbedo = LoadEmbeddedPngTexture(
                    BloodOathStoneAlbedoFile,
                    "ValheimTTT_BloodOathStone_Albedo",
                    linear: false);
            }

            if (_cachedBloodOathNormal == null)
            {
                _cachedBloodOathNormal = LoadEmbeddedPngTexture(
                    BloodOathStoneNormalFile,
                    "ValheimTTT_BloodOathStone_Normal",
                    linear: true);
            }

            if (_cachedBloodOathEmission == null)
            {
                _cachedBloodOathEmission = LoadEmbeddedPngTexture(
                    BloodOathStoneEmissionFile,
                    "ValheimTTT_BloodOathStone_Emission",
                    linear: false);
            }

            Material? mat = CloneValheimPieceMaterial();
            if (mat == null)
            {
                return null;
            }

            mat.name = "ValheimTTT_BloodOathStone_Mat";
            mat.hideFlags = HideFlags.HideAndDontSave;

            if (_cachedBloodOathAlbedo != null && mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", _cachedBloodOathAlbedo);
                mat.SetTextureScale("_MainTex", Vector2.one);
                mat.SetTextureOffset("_MainTex", Vector2.zero);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", Color.white);
            }

            if (_cachedBloodOathNormal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", _cachedBloodOathNormal);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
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

            if (_cachedBloodOathEmission != null && mat.HasProperty("_EmissionMap"))
            {
                mat.SetTexture("_EmissionMap", _cachedBloodOathEmission);
                mat.SetTextureScale("_EmissionMap", Vector2.one);
                mat.SetTextureOffset("_EmissionMap", Vector2.zero);
            }

            if (mat.HasProperty("_EmissionColor"))
            {
                mat.SetColor("_EmissionColor", new Color(1.0f, 0.22f, 0.16f, 1.0f) * 1.85f);
                mat.EnableKeyword("_EMISSION");
            }

            _cachedBloodOathMaterial = mat;
            return _cachedBloodOathMaterial;
        }

        private static Material? CloneValheimPieceMaterial()
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            Material? template = TryFindPieceMaterialFromPrefab("stone_wall_2x1")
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

            MeshRenderer[] renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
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

                    if (string.Equals(candidate.shader.name, "Custom/Piece", StringComparison.Ordinal))
                    {
                        return candidate;
                    }

                    if (fallback == null)
                    {
                        fallback = candidate;
                    }
                }
            }

            return fallback;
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
