using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Compiler
{
    public struct StaticBlockEntry
    {
        public int BlockIndex;
        public BlockDefinitionSO Definition;
        public PlacedBlockData Data;
        public Vector3Int? OverrideBoxDimensions;
    }

    public struct BakedHullResult
    {
        public Mesh CombinedMesh;
        public Material[] Materials;
        public Bounds LocalBounds;
        public int VertexCount;
        public int TriangleCount;
        public Dictionary<int, (int vertexStart, int vertexCount)> BlockVertexRanges;
    }

    public static class MeshBaker
    {
        private static Material _sharedVertexColorMat;

        /// <summary>
        /// Returns a URP opaque material that renders baked per-block vertex colors with directional lighting.
        /// </summary>
        public static Material GetOrCreateDefaultVertexColorMaterial()
        {
            if (_sharedVertexColorMat != null) return _sharedVertexColorMat;

            // URP Particles/Lit natively multiplies vertex color * lighting and supports Opaque surface mode
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Lit")
                            ?? Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Standard");

            var mat = new Material(shader) { name = "BakedHullVertexColorMat" };
            mat.SetFloat("_Surface", 0f); // Opaque
            mat.SetFloat("_ZWrite", 1f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.One);
            mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Geometry;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Smoothness", 0.35f);

            _sharedVertexColorMat = mat;
            return _sharedVertexColorMat;
        }

        private sealed class CachedMeshArrays
        {
            public Vector3[] Vertices;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] UVs;
            public int[] Triangles;
        }

        private struct PreparedBlockMesh
        {
            public int BlockIndex;
            public CachedMeshArrays Source;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
            public float GridScale;
            public Color32 Color;
        }

        public static BakedHullResult BakeStaticHull(
            List<StaticBlockEntry> entries,
            float gridScale,
            Vector3 centerOfMassOffset,
            Material overrideDefaultMaterial = null,
            Quaternion? forwardAlignment = null)
        {
            if (entries == null || entries.Count == 0)
            {
                return new BakedHullResult
                {
                    CombinedMesh = new Mesh { name = "EmptyBakedHull" },
                    Materials = new Material[0],
                    LocalBounds = new Bounds(Vector3.zero, Vector3.one)
                };
            }

            Material fallbackMat = overrideDefaultMaterial != null
                ? overrideDefaultMaterial
                : GetOrCreateDefaultVertexColorMaterial();

            Quaternion align = forwardAlignment ?? Quaternion.identity;

            // 1. Read each unique source Mesh's arrays ONCE and group entries by Material (zero per-block Mesh clones!)
            var sourceCache = new Dictionary<Mesh, CachedMeshArrays>(32);
            var groups = new Dictionary<Material, List<PreparedBlockMesh>>(16);
            var groupOrder = new List<Material>(16);

            int totalVertices = 0;
            int totalTriangles = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                StaticBlockEntry entry = entries[i];
                Mesh sourceMesh = entry.OverrideBoxDimensions.HasValue
                    ? ProceduralBlockMesh.GetOrCreateBox(entry.OverrideBoxDimensions.Value, directionalAtlas: true)
                    : ResolveReadableMesh(entry.Definition, entry.Data.IsMirrored);
                if (sourceMesh == null) continue;

                if (!sourceCache.TryGetValue(sourceMesh, out CachedMeshArrays cached))
                {
                    Vector3[] verts = sourceMesh.vertices;
                    Vector3[] norms = sourceMesh.normals;
                    if (norms == null || norms.Length != verts.Length)
                    {
                        sourceMesh.RecalculateNormals();
                        norms = sourceMesh.normals;
                    }

                    Vector2[] uvs = sourceMesh.uv;
                    if (uvs == null || uvs.Length != verts.Length)
                        uvs = new Vector2[verts.Length];

                    Vector4[] tans = sourceMesh.tangents;
                    if (tans == null || tans.Length != verts.Length)
                    {
                        sourceMesh.RecalculateTangents();
                        tans = sourceMesh.tangents;
                        if (tans == null || tans.Length != verts.Length)
                            tans = new Vector4[verts.Length];
                    }

                    cached = new CachedMeshArrays
                    {
                        Vertices = verts,
                        Normals = norms,
                        Tangents = tans,
                        UVs = uvs,
                        Triangles = sourceMesh.triangles
                    };
                    sourceCache[sourceMesh] = cached;
                }

                if (cached.Vertices.Length == 0 || cached.Triangles.Length == 0) continue;

                Vector3 localPos = align * (GridMath.GridToWorld(entry.Data.Position, gridScale) - centerOfMassOffset);
                Quaternion localRot = align * entry.Data.Rotation.ToQuaternion();

                Material groupMat = entry.Definition.Material != null ? entry.Definition.Material : fallbackMat;
                if (!groups.TryGetValue(groupMat, out List<PreparedBlockMesh> list))
                {
                    list = new List<PreparedBlockMesh>(64);
                    groups[groupMat] = list;
                    groupOrder.Add(groupMat);
                }

                list.Add(new PreparedBlockMesh
                {
                    BlockIndex = entry.BlockIndex,
                    Source = cached,
                    LocalPos = localPos,
                    LocalRot = localRot,
                    GridScale = gridScale,
                    Color = entry.Data.GetColor()
                });

                totalVertices += cached.Vertices.Length;
                totalTriangles += cached.Triangles.Length;
            }

            if (totalVertices == 0)
            {
                return new BakedHullResult
                {
                    CombinedMesh = new Mesh { name = "EmptyBakedHull" },
                    Materials = new Material[0],
                    LocalBounds = new Bounds(Vector3.zero, Vector3.one)
                };
            }

            // 2. Directly assemble flat vertex/normal/tangent/UV/color/submesh arrays with zero intermediate Mesh allocations
            var outVerts = new Vector3[totalVertices];
            var outNorms = new Vector3[totalVertices];
            var outTans = new Vector4[totalVertices];
            var outUvs = new Vector2[totalVertices];
            var outColors = new Color32[totalVertices];
            var submeshTris = new int[groupOrder.Count][];
            var blockVertexRanges = new Dictionary<int, (int vertexStart, int vertexCount)>(entries.Count);

            int vCursor = 0;

            for (int g = 0; g < groupOrder.Count; g++)
            {
                List<PreparedBlockMesh> groupList = groups[groupOrder[g]];

                int groupTriLen = 0;
                for (int j = 0; j < groupList.Count; j++)
                    groupTriLen += groupList[j].Source.Triangles.Length;

                var tris = new int[groupTriLen];
                int tCursor = 0;

                for (int j = 0; j < groupList.Count; j++)
                {
                    PreparedBlockMesh item = groupList[j];
                    CachedMeshArrays src = item.Source;
                    int vCount = src.Vertices.Length;
                    int vStart = vCursor;

                    blockVertexRanges[item.BlockIndex] = (vStart, vCount);

                    Vector3 pos = item.LocalPos;
                    Quaternion rot = item.LocalRot;
                    float scale = item.GridScale;
                    Color32 col = item.Color;
                    bool isIdentityRot = rot == Quaternion.identity;

                    Vector3[] sVerts = src.Vertices;
                    Vector3[] sNorms = src.Normals;
                    Vector4[] sTans = src.Tangents;
                    Vector2[] sUvs = src.UVs;

                    if (isIdentityRot)
                    {
                        for (int k = 0; k < vCount; k++)
                        {
                            int dst = vStart + k;
                            Vector3 sv = sVerts[k];
                            outVerts[dst] = new Vector3(sv.x * scale + pos.x, sv.y * scale + pos.y, sv.z * scale + pos.z);
                            outNorms[dst] = sNorms[k];
                            outTans[dst] = sTans[k];
                            outUvs[dst] = sUvs[k];
                            outColors[dst] = col;
                        }
                    }
                    else
                    {
                        for (int k = 0; k < vCount; k++)
                        {
                            int dst = vStart + k;
                            outVerts[dst] = pos + rot * (sVerts[k] * scale);
                            outNorms[dst] = rot * sNorms[k];
                            Vector4 st = sTans[k];
                            Vector3 rt = rot * new Vector3(st.x, st.y, st.z);
                            outTans[dst] = new Vector4(rt.x, rt.y, rt.z, st.w);
                            outUvs[dst] = sUvs[k];
                            outColors[dst] = col;
                        }
                    }

                    int[] sTris = src.Triangles;
                    for (int k = 0; k < sTris.Length; k++)
                    {
                        tris[tCursor++] = sTris[k] + vStart;
                    }

                    vCursor += vCount;
                }

                submeshTris[g] = tris;
            }

            var finalMesh = new Mesh { name = "BakedStaticHullMesh" };
            if (totalVertices > 65000) finalMesh.indexFormat = IndexFormat.UInt32;

            finalMesh.vertices = outVerts;
            finalMesh.normals = outNorms;
            finalMesh.tangents = outTans;
            finalMesh.uv = outUvs;
            finalMesh.colors32 = outColors;
            finalMesh.subMeshCount = groupOrder.Count;
            for (int g = 0; g < groupOrder.Count; g++)
            {
                finalMesh.SetTriangles(submeshTris[g], g, calculateBounds: false);
            }
            finalMesh.RecalculateBounds();
            // Note: intentionally skip finalMesh.Optimize() so per-block vertex color ranges remain exact for localized damage scorching.

            return new BakedHullResult
            {
                CombinedMesh = finalMesh,
                Materials = groupOrder.ToArray(),
                LocalBounds = finalMesh.bounds,
                VertexCount = totalVertices,
                TriangleCount = totalTriangles / 3,
                BlockVertexRanges = blockVertexRanges
            };
        }

        private static Mesh ResolveReadableMesh(BlockDefinitionSO def, bool mirrored = false)
        {
            if (def.StaticMesh != null && !mirrored)
            {
                if (def.StaticMesh.isReadable) return def.StaticMesh;
                Debug.LogWarning($"[MeshBaker] StaticMesh on '{def.BlockId}' does not have Read/Write Enabled in Import Settings. Falling back to procedural mesh.");
            }
            return ProceduralBlockMesh.GetOrCreate(def, mirrored);
        }
    }
}