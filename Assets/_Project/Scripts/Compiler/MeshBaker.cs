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

            // Group CombineInstances by Material to minimize draw calls, tracking exact per-block vertex ranges
            var groups = new Dictionary<Material, List<(CombineInstance combine, int blockIndex, int vertCount)>>();
            var tempMeshes = new List<Mesh>(entries.Count);
            int estimatedVertices = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                StaticBlockEntry entry = entries[i];
                Mesh sourceMesh = entry.OverrideBoxDimensions.HasValue
                    ? ProceduralBlockMesh.GetOrCreateBox(entry.OverrideBoxDimensions.Value, directionalAtlas: true)
                    : ResolveReadableMesh(entry.Definition, entry.Data.IsMirrored);
                if (sourceMesh == null) continue;

                // Clone mesh and bake painted block color into vertex colors
                Mesh coloredClone = CreateVertexColoredClone(sourceMesh, entry.Data.GetColor());
                tempMeshes.Add(coloredClone);
                estimatedVertices += coloredClone.vertexCount;

                Quaternion align = forwardAlignment ?? Quaternion.identity;
                Vector3 localPos = align * (GridMath.GridToWorld(entry.Data.Position, gridScale) - centerOfMassOffset);
                Quaternion localRot = align * entry.Data.Rotation.ToQuaternion();
                Vector3 localScale = Vector3.one * gridScale;

                Material groupMat = entry.Definition.Material != null ? entry.Definition.Material : fallbackMat;
                if (!groups.TryGetValue(groupMat, out var list))
                {
                    list = new List<(CombineInstance, int, int)>();
                    groups[groupMat] = list;
                }

                list.Add((
                    new CombineInstance
                    {
                        mesh = coloredClone,
                        transform = Matrix4x4.TRS(localPos, localRot, localScale)
                    },
                    entry.BlockIndex,
                    coloredClone.vertexCount
                ));
            }

            // Combine each material group into one submesh, preserving exact vertex offsets per block for localized scorching
            var materials = new List<Material>(groups.Count);
            var submeshCombines = new List<CombineInstance>(groups.Count);
            var tempGroupMeshes = new List<Mesh>(groups.Count);
            var blockVertexRanges = new Dictionary<int, (int vertexStart, int vertexCount)>(entries.Count);
            int runningVertexOffset = 0;

            foreach (var kvp in groups)
            {
                var groupList = kvp.Value;
                var combines = new CombineInstance[groupList.Count];
                for (int j = 0; j < groupList.Count; j++)
                {
                    combines[j] = groupList[j].combine;
                    blockVertexRanges[groupList[j].blockIndex] = (runningVertexOffset, groupList[j].vertCount);
                    runningVertexOffset += groupList[j].vertCount;
                }

                var groupMesh = new Mesh { name = $"HullGroup_{kvp.Key.name}" };
                if (estimatedVertices > 65000) groupMesh.indexFormat = IndexFormat.UInt32;

                groupMesh.CombineMeshes(combines, mergeSubMeshes: true, useMatrices: true);
                tempGroupMeshes.Add(groupMesh);

                materials.Add(kvp.Key);
                submeshCombines.Add(new CombineInstance
                {
                    mesh = groupMesh,
                    transform = Matrix4x4.identity
                });
            }

            var finalMesh = new Mesh { name = "BakedStaticHullMesh" };
            if (estimatedVertices > 65000) finalMesh.indexFormat = IndexFormat.UInt32;

            finalMesh.CombineMeshes(submeshCombines.ToArray(), mergeSubMeshes: false, useMatrices: false);
            finalMesh.RecalculateBounds();
            // Note: intentionally skip finalMesh.Optimize() so per-block vertex color ranges remain exact for localized damage scorching.

            // Clean up all temporary staging meshes
            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (Application.isPlaying) Object.Destroy(tempMeshes[i]);
                else Object.DestroyImmediate(tempMeshes[i]);
            }
            for (int i = 0; i < tempGroupMeshes.Count; i++)
            {
                if (Application.isPlaying) Object.Destroy(tempGroupMeshes[i]);
                else Object.DestroyImmediate(tempGroupMeshes[i]);
            }

            return new BakedHullResult
            {
                CombinedMesh = finalMesh,
                Materials = materials.ToArray(),
                LocalBounds = finalMesh.bounds,
                VertexCount = finalMesh.vertexCount,
                TriangleCount = finalMesh.triangles.Length / 3,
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

        private static Mesh CreateVertexColoredClone(Mesh source, Color blockColor)
        {
            var clone = new Mesh();
            Vector3[] verts = source.vertices;
            clone.vertices = verts;
            clone.triangles = source.triangles;

            if (source.normals != null && source.normals.Length == verts.Length)
                clone.normals = source.normals;
            else
                clone.RecalculateNormals();

            // Ensure consistent UV stream across all combined meshes
            if (source.uv != null && source.uv.Length == verts.Length)
                clone.uv = source.uv;
            else
                clone.uv = new Vector2[verts.Length];

            // Preserve tangents so tangent-space normal maps render accurately on baked hulls
            if (source.tangents != null && source.tangents.Length == verts.Length)
                clone.tangents = source.tangents;
            else
                clone.RecalculateTangents();

            Color32 c32 = blockColor;
            var colors = new Color32[verts.Length];
            for (int i = 0; i < colors.Length; i++) colors[i] = c32;
            clone.colors32 = colors;

            return clone;
        }
    }
}