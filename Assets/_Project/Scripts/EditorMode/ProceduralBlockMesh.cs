using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    public static class ProceduralBlockMesh
    {
        private static readonly Dictionary<(Vector3Int, int, bool), Mesh> MeshCache = new();
        private const float AtlasPad = 0.008f;

        /// <summary>
        /// Returns true if the block uses a 2x2 directional face atlas (Front, Back, Top, Sides/Bottom)
        /// instead of full-tile 0..1 structural armor UVs.
        /// </summary>
        public static bool UsesDirectionalAtlas(BlockDefinitionSO def)
        {
            if (def == null) return false;
            if (def.Category == BlockCategory.Slope) return false;
            if (def.Category != BlockCategory.Hull) return true;

            string id = (def.BlockId ?? string.Empty).ToLowerInvariant();
            return id.Contains("ammo") || id.Contains("rocket") || id.Contains("conveyor")
                   || id.Contains("hub") || id.Contains("upgrade")
                   || id.Contains("shield") || id.Contains("cockpit")
                   || id.Contains("bridge") || id.Contains("conduit")
                   || id.Contains("engine") || id.Contains("reactor") || id.Contains("turret");
        }

        public static Mesh GetOrCreateBox(Vector3Int dimensions, bool directionalAtlas)
        {
            var key = (dimensions, 0, directionalAtlas);
            if (MeshCache.TryGetValue(key, out Mesh cached) && cached != null)
                return cached;

            Mesh mesh = BuildBoxMesh(dimensions, directionalAtlas);
            MeshCache[key] = mesh;
            return mesh;
        }

        public static bool IsLargeSphereReactor(BlockDefinitionSO def)
        {
            return def != null
                   && def.Category == BlockCategory.Reactor
                   && def.Dimensions.x >= 2
                   && def.Dimensions.y >= 2
                   && def.Dimensions.z >= 2;
        }

        public static bool IsExteriorCargoBay(BlockDefinitionSO def)
        {
            return def != null
                   && def.IsCargoBay
                   && def.Dimensions.x >= 2
                   && def.Dimensions.y >= 2;
        }

        public static Mesh GetOrCreate(BlockDefinitionSO def, bool mirrored = false)
        {
            if (def.StaticMesh != null && !mirrored) return def.StaticMesh;

            bool isSlope = def.Category == BlockCategory.Slope;
            bool isEngine = def.Category == BlockCategory.Engine;
            bool isLargeReactor = IsLargeSphereReactor(def);
            bool isCargoBay = IsExteriorCargoBay(def);
            bool isCustomFootprint = !isSlope && !isEngine && !isLargeReactor && !isCargoBay && def.FootprintShape != BlockFootprintShape.Box;
            bool directionalAtlas = !isSlope && UsesDirectionalAtlas(def);
            int baseShape = isSlope
                ? (1 + (int)def.SlopeShape)
                : (isEngine ? 10 : (isLargeReactor ? 20 : (isCargoBay ? 30 : (isCustomFootprint ? 40 : 0))));
            int footprintOffset = (int)def.FootprintShape * 1000;
            int shapeKey = (mirrored ? (baseShape + 100) : baseShape) + footprintOffset;
            var key = (def.Dimensions, shapeKey, directionalAtlas);

            if (MeshCache.TryGetValue(key, out Mesh cached) && cached != null)
                return cached;

            Mesh mesh;
            if (isEngine)
            {
                mesh = BuildThrusterWithBellNozzleMesh(def.Dimensions, directionalAtlas, def.FootprintShape);
            }
            else if (isLargeReactor)
            {
                mesh = BuildLargeReactorPlatformAndSphereMesh(def.Dimensions, directionalAtlas, def.FootprintShape);
            }
            else if (isCargoBay)
            {
                mesh = BuildExteriorCargoBayMesh(def.Dimensions, directionalAtlas);
            }
            else if (isCustomFootprint)
            {
                mesh = BuildCustomVoxelFootprintMesh(def.Dimensions, def.FootprintShape, directionalAtlas);
            }
            else if (!isSlope)
            {
                mesh = BuildBoxMesh(def.Dimensions, directionalAtlas);
            }
            else
            {
                mesh = def.SlopeShape switch
                {
                    SlopeShape.ArrowheadTriangle => BuildArrowheadTriangleMesh(def.Dimensions),
                    SlopeShape.CornerPyramid => BuildCornerPyramidMesh(def.Dimensions),
                    SlopeShape.InvertedCornerPyramid => BuildInvertedCornerPyramidMesh(def.Dimensions),
                    _ => BuildWedgeMesh(def.Dimensions)
                };
            }

            if (mirrored)
            {
                mesh = CreateLocalXMirroredMesh(mesh, def.Dimensions);
            }

            MeshCache[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// Creates an exact local-X reflection of a procedural block mesh (preserving grid bounds and outward winding)
        /// so chiral 3D slopes like CornerPyramid mirror cleanly across X, Y, and Z planes.
        /// </summary>
        private static Mesh CreateLocalXMirroredMesh(Mesh source, Vector3Int dim)
        {
            float mirrorSumX = dim.x - 1f; // Reflects [-0.5, dim.x - 0.5] onto itself
            Vector3[] srcVerts = source.vertices;
            var verts = new Vector3[srcVerts.Length];
            for (int i = 0; i < srcVerts.Length; i++)
            {
                Vector3 p = srcVerts[i];
                verts[i] = new Vector3(mirrorSumX - p.x, p.y, p.z);
            }

            int[] srcTris = source.triangles;
            var tris = new int[srcTris.Length];
            for (int i = 0; i < srcTris.Length; i += 3)
            {
                // Reverse triangle winding after odd reflection so normals point outward
                tris[i] = srcTris[i];
                tris[i + 1] = srcTris[i + 2];
                tris[i + 2] = srcTris[i + 1];
            }

            var mirrored = new Mesh { name = $"{source.name}_Mirrored" };
            mirrored.vertices = verts;
            mirrored.uv = source.uv;
            mirrored.colors32 = source.colors32;
            mirrored.triangles = tris;
            mirrored.RecalculateNormals();
            mirrored.RecalculateTangents();
            mirrored.RecalculateBounds();
            return mirrored;
        }

        /// <summary>
        /// Creates a grid-aligned GameObject for a block when EditorPrefab is not yet assigned.
        /// </summary>
        public static GameObject CreateFallbackVisual(BlockDefinitionSO def, Material fallbackMaterial, bool addCollider, bool mirrored = false)
        {
            return CreateFallbackVisual(def, fallbackMaterial, addCollider, mirrored, out _, out _);
        }

        /// <summary>
        /// Fast overload that also returns the single Renderer and Collider directly for simple
        /// single-object blocks (Hull, Slope, Conduit, Cargo Hold, etc.) so ShipGrid can skip
        /// expensive GetComponentsInChildren tree scans when loading 10,000+ block blueprints.
        /// </summary>
        public static GameObject CreateFallbackVisual(
            BlockDefinitionSO def,
            Material fallbackMaterial,
            bool addCollider,
            bool mirrored,
            out Renderer singleRenderer,
            out Collider singleCollider)
        {
            singleRenderer = null;
            singleCollider = null;

            var root = new GameObject(def.BlockId);
            Material mat = def.Material != null ? def.Material : fallbackMaterial;

            if (def.Category == BlockCategory.Weapon)
            {
                bool isFixedCasemate = !def.HasGunBase && def.WeaponDefinition != null && def.WeaponDefinition.IsFixedArc;

                // 1. Render the solid Gun Base (y == 0) or Fixed Laser Rear Breech (rear half of Z)
                if (def.HasGunBase && def.Dimensions.y > 1)
                {
                    var mf = root.AddComponent<MeshFilter>();
                    var mr = root.AddComponent<MeshRenderer>();
                    mf.sharedMesh = GetOrCreateBox(new Vector3Int(def.Dimensions.x, 1, def.Dimensions.z), directionalAtlas: true);
                    mr.sharedMaterial = mat;
                }
                else if (isFixedCasemate)
                {
                    int rearLen = Mathf.Max(1, def.Dimensions.z / 2);
                    var mf = root.AddComponent<MeshFilter>();
                    var mr = root.AddComponent<MeshRenderer>();
                    mf.sharedMesh = GetOrCreateBox(new Vector3Int(def.Dimensions.x, def.Dimensions.y, rearLen), directionalAtlas: true);
                    mr.sharedMaterial = mat;
                }

                // 2. Attach the ACTUAL 3D barbette/turret/barrels (matching CombatArenaScene 1:1!)
                var weaponMountGo = new GameObject("WeaponVisual");
                weaponMountGo.transform.SetParent(root.transform, false);

                Vector3 avgCenter = new Vector3(
                    (def.Dimensions.x - 1) * 0.5f,
                    (def.Dimensions.y - 1) * 0.5f,
                    (def.Dimensions.z - 1) * 0.5f
                );

                float dimScale;
                if (isFixedCasemate)
                {
                    weaponMountGo.transform.localPosition = avgCenter;
                    dimScale = 1f;
                }
                else if (def.HasGunBase && def.Dimensions.y > 1)
                {
                    weaponMountGo.transform.localPosition = avgCenter + Vector3.up * 0.5f;
                    dimScale = Mathf.Max(1f, (def.Dimensions.x + (def.Dimensions.y - 1) + def.Dimensions.z) / 3f);
                }
                else
                {
                    weaponMountGo.transform.localPosition = avgCenter;
                    dimScale = Mathf.Max(1f, (def.Dimensions.x + def.Dimensions.y + def.Dimensions.z) / 3f);
                }

                weaponMountGo.transform.localScale = Vector3.one * dimScale;
                VoxelStarship.Compiler.TurretMount.BuildWeaponVisual(
                    weaponMountGo.transform,
                    def,
                    Color.white,
                    mat,
                    out _, out _, out _,
                    applyPropertyBlocks: false
                );

                if (addCollider)
                {
                    var bc = root.AddComponent<BoxCollider>();
                    bc.size = def.Dimensions;
                    bc.center = avgCenter;
                }
                return root;
            }

            var defaultMf = root.AddComponent<MeshFilter>();
            var defaultMr = root.AddComponent<MeshRenderer>();

            Mesh mesh = GetOrCreate(def, mirrored);
            defaultMf.sharedMesh = mesh;
            defaultMr.sharedMaterial = mat;

            bool hasChildRenderers = false;
            if (def.Category == BlockCategory.Engine)
            {
                BuildThrusterGlowVisual(root.transform, def.Dimensions, out _, out _);
                hasChildRenderers = true;
            }
            else if (IsLargeSphereReactor(def))
            {
                BuildReactorGlowVisual(root.transform, def.Dimensions);
                hasChildRenderers = true;
            }
            else if (IsExteriorCargoBay(def))
            {
                BuildCargoBayForcefieldVisual(root.transform, def.Dimensions);
                hasChildRenderers = true;
            }

            Collider addedCol = null;
            if (addCollider)
            {
                if (def.Category == BlockCategory.Slope)
                {
                    var mc = root.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh;
                    mc.convex = true;
                    addedCol = mc;
                }
                else if (def.FootprintShape != BlockFootprintShape.Box)
                {
                    // Non-convex MeshCollider on static editor blocks allows exact raycasting
                    // through missing corners of Star3D, PlusCross3D, TShape, HFrame, and round mega-blocks!
                    var mc = root.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh;
                    mc.convex = false;
                    addedCol = mc;
                }
                else
                {
                    var bc = root.AddComponent<BoxCollider>();
                    bc.size = def.Dimensions;
                    bc.center = new Vector3(
                        (def.Dimensions.x - 1) * 0.5f,
                        (def.Dimensions.y - 1) * 0.5f,
                        (def.Dimensions.z - 1) * 0.5f
                    );
                    addedCol = bc;
                }
            }

            if (!hasChildRenderers)
            {
                singleRenderer = defaultMr;
                singleCollider = addedCol;
            }

            return root;
        }

        private static Mesh BuildBoxMesh(Vector3Int dim, bool useDirectionalAtlas)
        {
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            float z0 = -0.5f, z1 = dim.z - 0.5f;

            Vector3[] v =
            {
                // Front (+Z)
                new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1),
                // Back (-Z)
                new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0),
                // Left (-X)
                new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0),
                // Right (+X)
                new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1),
                // Top (+Y)
                new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(x0, y1, z0),
                // Bottom (-Y)
                new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1),
            };

            Vector2[] uv = new Vector2[24];
            if (useDirectionalAtlas)
            {
                // 2x2 Quadrant Atlas (with bleed padding to prevent mipmap seams):
                // Top-Left  (0..0.5, 0.5..1): Front (+Z)
                // Top-Right (0.5..1, 0.5..1): Back (-Z)
                // Bot-Left  (0..0.5, 0..0.5): Top (+Y), with V=max facing Forward (+Z)
                // Bot-Right (0.5..1, 0..0.5): Sides (+X/-X) & Bottom (-Y), with U=min at Back (-Z), U=max at Front (+Z)
                AssignQuadUV(uv, 0,  0f,   0.5f, 0.5f, 1f, flipU: true);  // Front (+Z)
                AssignQuadUV(uv, 4,  0.5f, 1f,   0.5f, 1f, flipU: true);  // Back (-Z)
                AssignQuadUV(uv, 8,  0.5f, 1f,   0f,   0.5f, flipU: false); // Left (-X): v0=z0(back)->uMin, v1=z1(front)->uMax
                AssignQuadUV(uv, 12, 0.5f, 1f,   0f,   0.5f, flipU: true);  // Right (+X): v0=z1(front)->uMax, v1=z0(back)->uMin
                AssignTopQuadUV(uv, 16, 0f, 0.5f, 0f, 0.5f);               // Top (+Y): v0,v1=z1(front)->vMax, v2,v3=z0(back)->vMin
                AssignQuadUV(uv, 20, 0.5f, 1f,   0f,   0.5f, flipU: false); // Bottom (-Y)
            }
            else
            {
                // Full 0..dim tiling for structural hull plating
                float sx = dim.x, sy = dim.y, sz = dim.z;
                // Front (+Z)
                uv[0] = new(sx, 0); uv[1] = new(0, 0); uv[2] = new(0, sy); uv[3] = new(sx, sy);
                // Back (-Z)
                uv[4] = new(sx, 0); uv[5] = new(0, 0); uv[6] = new(0, sy); uv[7] = new(sx, sy);
                // Left (-X)
                uv[8] = new(0, 0); uv[9] = new(sz, 0); uv[10] = new(sz, sy); uv[11] = new(0, sy);
                // Right (+X)
                uv[12] = new(sz, 0); uv[13] = new(0, 0); uv[14] = new(0, sy); uv[15] = new(sz, sy);
                // Top (+Y)
                uv[16] = new(0, sz); uv[17] = new(sx, sz); uv[18] = new(sx, 0); uv[19] = new(0, 0);
                // Bottom (-Y)
                uv[20] = new(0, 0); uv[21] = new(sx, 0); uv[22] = new(sx, sz); uv[23] = new(0, sz);
            }

            int[] t = new int[36];
            for (int face = 0; face < 6; face++)
            {
                int vi = face * 4;
                int ti = face * 6;
                t[ti + 0] = vi + 0;
                t[ti + 1] = vi + 1;
                t[ti + 2] = vi + 2;
                t[ti + 3] = vi + 0;
                t[ti + 4] = vi + 2;
                t[ti + 5] = vi + 3;
            }

            var mesh = new Mesh { name = $"FallbackBox_{dim.x}x{dim.y}x{dim.z}{(useDirectionalAtlas ? "_Atlas" : "")}" };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.colors32 = CreateWhiteColors(v.Length);
            mesh.triangles = t;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AssignQuadUV(Vector2[] uv, int start, float u0, float u1, float v0, float v1, bool flipU)
        {
            float ua = u0 + AtlasPad;
            float ub = u1 - AtlasPad;
            float va = v0 + AtlasPad;
            float vb = v1 - AtlasPad;

            if (flipU)
            {
                uv[start + 0] = new Vector2(ub, va);
                uv[start + 1] = new Vector2(ua, va);
                uv[start + 2] = new Vector2(ua, vb);
                uv[start + 3] = new Vector2(ub, vb);
            }
            else
            {
                uv[start + 0] = new Vector2(ua, va);
                uv[start + 1] = new Vector2(ub, va);
                uv[start + 2] = new Vector2(ub, vb);
                uv[start + 3] = new Vector2(ua, vb);
            }
        }

        private static void AssignTopQuadUV(Vector2[] uv, int start, float u0, float u1, float v0, float v1)
        {
            float ua = u0 + AtlasPad;
            float ub = u1 - AtlasPad;
            float va = v0 + AtlasPad;
            float vb = v1 - AtlasPad;

            // v0=(x0,z1), v1=(x1,z1), v2=(x1,z0), v3=(x0,z0) -> front (+Z) at top (vb)
            uv[start + 0] = new Vector2(ua, vb);
            uv[start + 1] = new Vector2(ub, vb);
            uv[start + 2] = new Vector2(ub, va);
            uv[start + 3] = new Vector2(ua, va);
        }

        /// <summary>
        /// Flat-shaded armor wedge tapering along +X (full height at x0, tapered to y0 at x1).
        /// </summary>
        private static Mesh BuildWedgeMesh(Vector3Int dim)
        {
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            float z0 = -0.5f, z1 = dim.z - 0.5f;

            Vector3 blb = new(x0, y0, z0);
            Vector3 brb = new(x1, y0, z0);
            Vector3 blt = new(x0, y1, z0);
            Vector3 flb = new(x0, y0, z1);
            Vector3 frb = new(x1, y0, z1);
            Vector3 flt = new(x0, y1, z1);

            Vector3[] v =
            {
                // Bottom (-Y)
                blb, brb, frb, blb, frb, flb,
                // Left (-X)
                flb, flt, blt, flb, blt, blb,
                // Back (-Z)
                blb, blt, brb,
                // Front (+Z)
                flb, frb, flt,
                // Slope (+X/+Y)
                blt, flt, frb, blt, frb, brb
            };

            float sx = dim.x;
            float sy = dim.y;
            float sz = dim.z;
            float slopeTiles = Mathf.Max(1f, Mathf.Round(Mathf.Sqrt(sx * sx + sy * sy)));

            Vector2[] uv =
            {
                // Bottom (-Y)
                new(0, 0), new(sx, 0), new(sx, sz), new(0, 0), new(sx, sz), new(0, sz),
                // Left (-X)
                new(sz, 0), new(sz, sy), new(0, sy), new(sz, 0), new(0, sy), new(0, 0),
                // Back (-Z)
                new(0, 0), new(0, sy), new(sx, 0),
                // Front (+Z)
                new(0, 0), new(sx, 0), new(0, sy),
                // Slope (+X/+Y) - tiles cleanly down the angled armor ramp
                new(0, slopeTiles), new(sz, slopeTiles), new(sz, 0), new(0, slopeTiles), new(sz, 0), new(0, 0)
            };

            int[] t = new int[v.Length];
            for (int i = 0; i < v.Length; i++) t[i] = i;

            var mesh = new Mesh { name = $"FallbackWedge_{dim.x}x{dim.y}x{dim.z}" };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.colors32 = CreateWhiteColors(v.Length);
            mesh.triangles = t;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Flat right-triangular prism in XZ (e.g. 3x1x5 Star Destroyer arrowhead wing edge):
        /// straight flush walls on -X and -Z, flat triangular top/bottom, and a sharp diagonal
        /// leading edge sloping from rear-outer (x1, z0) to front-inner tip (x0, z1).
        /// </summary>
        private static Mesh BuildArrowheadTriangleMesh(Vector3Int dim)
        {
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            float z0 = -0.5f, z1 = dim.z - 0.5f;

            Vector3 blb = new(x0, y0, z0);
            Vector3 brb = new(x1, y0, z0);
            Vector3 flb = new(x0, y0, z1);
            Vector3 blt = new(x0, y1, z0);
            Vector3 brt = new(x1, y1, z0);
            Vector3 flt = new(x0, y1, z1);

            Vector3[] v =
            {
                // Top (+Y) right triangle
                blt, flt, brt,
                // Bottom (-Y) right triangle
                blb, brb, flb,
                // Inner straight wall (-X)
                blb, flb, flt, blb, flt, blt,
                // Rear straight wall (-Z)
                brb, blb, blt, brb, blt, brt,
                // Diagonal arrowhead leading edge (+X/+Z)
                flb, brb, brt, flb, brt, flt
            };

            float sx = dim.x;
            float sy = dim.y;
            float sz = dim.z;
            float diagLen = Mathf.Max(1f, Mathf.Round(Mathf.Sqrt(sx * sx + sz * sz)));

            Vector2[] uv =
            {
                // Top
                new(0, 0), new(0, sz), new(sx, 0),
                // Bottom
                new(0, 0), new(sx, 0), new(0, sz),
                // Inner -X
                new(0, 0), new(sz, 0), new(sz, sy), new(0, 0), new(sz, sy), new(0, sy),
                // Rear -Z
                new(sx, 0), new(0, 0), new(0, sy), new(sx, 0), new(0, sy), new(sx, sy),
                // Diagonal leading edge
                new(0, 0), new(diagLen, 0), new(diagLen, sy), new(0, 0), new(diagLen, sy), new(0, sy)
            };

            int[] t = new int[v.Length];
            for (int i = 0; i < v.Length; i++) t[i] = i;

            var mesh = new Mesh { name = $"FallbackArrowTri_{dim.x}x{dim.y}x{dim.z}" };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.colors32 = CreateWhiteColors(v.Length);
            mesh.triangles = t;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 3D corner-to-corner triangular slope (right tetrahedron, e.g. 1x1x1, 1x2x1, 2x1x2):
        /// flush corner walls on -X, -Y, -Z with a triangular diagonal ramp facing (+X, +Y, +Z).
        /// </summary>
        private static Mesh BuildCornerPyramidMesh(Vector3Int dim)
        {
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            float z0 = -0.5f, z1 = dim.z - 0.5f;

            Vector3 origin = new(x0, y0, z0);
            Vector3 tipX = new(x1, y0, z0);
            Vector3 tipY = new(x0, y1, z0);
            Vector3 tipZ = new(x0, y0, z1);

            Vector3[] v =
            {
                // Bottom (-Y)
                origin, tipX, tipZ,
                // Left (-X)
                origin, tipZ, tipY,
                // Back (-Z)
                origin, tipY, tipX,
                // 3D Corner-to-Corner Diagonal Slope (+X, +Y, +Z)
                tipZ, tipX, tipY
            };

            float sx = dim.x;
            float sy = dim.y;
            float sz = dim.z;
            float diag = Mathf.Max(1f, Mathf.Round(Mathf.Sqrt(sx * sx + sy * sy + sz * sz)));

            Vector2[] uv =
            {
                new(0, 0), new(sx, 0), new(0, sz),
                new(0, 0), new(sz, 0), new(0, sy),
                new(0, 0), new(0, sy), new(sx, 0),
                new(0, 0), new(diag, 0), new(diag * 0.5f, diag)
            };

            int[] t = new int[v.Length];
            for (int i = 0; i < v.Length; i++) t[i] = i;

            var mesh = new Mesh { name = $"FallbackCornerTri_{dim.x}x{dim.y}x{dim.z}" };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.colors32 = CreateWhiteColors(v.Length);
            mesh.triangles = t;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 3D inverted corner slope (complement to CornerPyramid, e.g. 2x1x2, 3x1x5):
        /// full rectangular base (-Y), full vertical walls on -X and -Z, flat triangular top (+Y),
        /// and a diagonal triangular ramp sloping down from the (+X,-Z) and (-X,+Z) top corners to (+X,-Y,+Z).
        /// Fits seamlessly into the inner triangular gap between CornerPyramid slopes.
        /// </summary>
        private static Mesh BuildInvertedCornerPyramidMesh(Vector3Int dim)
        {
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            float z0 = -0.5f, z1 = dim.z - 0.5f;

            Vector3 b00 = new(x0, y0, z0);
            Vector3 b10 = new(x1, y0, z0);
            Vector3 b01 = new(x0, y0, z1);
            Vector3 b11 = new(x1, y0, z1);

            Vector3 t00 = new(x0, y1, z0);
            Vector3 t10 = new(x1, y1, z0);
            Vector3 t01 = new(x0, y1, z1);

            Vector3[] v =
            {
                // Bottom (-Y) quad
                b00, b10, b11,
                b00, b11, b01,
                // Top (+Y) flat triangle
                t00, t01, t10,
                // Back (-Z) full quad
                b00, t00, t10,
                b00, t10, b10,
                // Left (-X) full quad
                b01, t01, t00,
                b01, t00, b00,
                // Right (+X) triangle
                b10, t10, b11,
                // Front (+Z) triangle
                b11, t01, b01,
                // Diagonal Inner-Corner Slope (+X, +Y, +Z)
                t10, t01, b11
            };

            float sx = dim.x;
            float sy = dim.y;
            float sz = dim.z;
            float diag = Mathf.Max(1f, Mathf.Round(Mathf.Sqrt(sx * sx + sy * sy + sz * sz)));

            Vector2[] uv =
            {
                // Bottom
                new(0, 0), new(sx, 0), new(sx, sz),
                new(0, 0), new(sx, sz), new(0, sz),
                // Top triangle
                new(0, 0), new(0, sz), new(sx, 0),
                // Back (-Z)
                new(0, 0), new(0, sy), new(sx, sy),
                new(0, 0), new(sx, sy), new(sx, 0),
                // Left (-X)
                new(0, 0), new(0, sy), new(sz, sy),
                new(0, 0), new(sz, sy), new(sz, 0),
                // Right (+X) triangle
                new(0, 0), new(0, sy), new(sz, 0),
                // Front (+Z) triangle
                new(sx, 0), new(0, sy), new(0, 0),
                // Diagonal slope
                new(diag, diag), new(0, diag), new(diag * 0.5f, 0)
            };

            int[] t = new int[v.Length];
            for (int i = 0; i < v.Length; i++) t[i] = i;

            var mesh = new Mesh { name = $"FallbackInvCornerTri_{dim.x}x{dim.y}x{dim.z}" };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.colors32 = CreateWhiteColors(v.Length);
            mesh.triangles = t;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Color32[] CreateWhiteColors(int count)
        {
            var colors = new Color32[count];
            var white = new Color32(255, 255, 255, 255);
            for (int i = 0; i < count; i++) colors[i] = white;
            return colors;
        }

        // =========================================================================
        // STAR DESTROYER HOLLOW HEMISPHERE / BELL THRUSTER NOZZLE
        // =========================================================================

        private static readonly Dictionary<Vector3Int, Mesh> ThrusterLinerCache = new();
        private static readonly Dictionary<Vector3Int, Mesh> ThrusterCoreCache = new();
        private static Material _sharedThrusterLinerMat;
        private static Material _sharedThrusterCoreMat;

        private static void ComputeBellDimensions(
            Vector3Int dim,
            out float cx, out float cy,
            out float zLip, out float zSplit,
            out float outerR, out float innerR, out float coreR, out float zCore)
        {
            cx = (dim.x - 1) * 0.5f;
            cy = (dim.y - 1) * 0.5f;
            float minCross = Mathf.Min(dim.x, dim.y);
            float bellLen = Mathf.Clamp(minCross * 0.62f, 0.54f, dim.z * 0.48f);

            zLip = -0.50f;
            zSplit = zLip + bellLen;
            outerR = minCross * 0.485f;
            innerR = outerR * 0.855f;
            coreR = outerR * 0.36f;
            zCore = zSplit - bellLen * 0.08f;
        }

        /// <summary>
        /// Builds an armored thruster casing (+Z) seamlessly joined to an open curved Star Destroyer
        /// hemispherical bell nozzle (-Z exhaust opening) with thick beveled rim and concave interior.
        /// When FootprintShape == RoundedCylinderZ (9x9 / 11x11 mega thrusters), builds a rounded
        /// cylindrical/octagonal drive barrel instead of a square box so corners stay completely open.
        /// </summary>
        private static Mesh BuildThrusterWithBellNozzleMesh(Vector3Int dim, bool directionalAtlas, BlockFootprintShape footprint = BlockFootprintShape.Box)
        {
            ComputeBellDimensions(dim, out float cx, out float cy, out float zLip, out float zSplit, out float outerR, out float innerR, out float coreR, out float zCore);

            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            float z1 = dim.z - 0.5f;
            float zBodyStart = Mathf.Min(zSplit + 0.02f, z1 - 0.1f);

            var verts = new List<Vector3>(512);
            var uvs = new List<Vector2>(512);
            var tris = new List<int>(1024);

            // Helper to add an oriented quad with clean UVs
            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uvMin, Vector2 uvMax)
            {
                int start = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(new Vector2(uvMin.x, uvMin.y));
                uvs.Add(new Vector2(uvMax.x, uvMin.y));
                uvs.Add(new Vector2(uvMax.x, uvMax.y));
                uvs.Add(new Vector2(uvMin.x, uvMax.y));
                tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
                tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
            }

            Vector2 sideMin = directionalAtlas ? new Vector2(0.5f + AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 sideMax = directionalAtlas ? new Vector2(1f - AtlasPad, 0.5f - AtlasPad) : new Vector2(dim.z, dim.y);
            Vector2 topMin  = directionalAtlas ? new Vector2(AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 topMax  = directionalAtlas ? new Vector2(0.5f - AtlasPad, 0.5f - AtlasPad) : new Vector2(dim.x, dim.z);
            Vector2 frontMin = directionalAtlas ? new Vector2(AtlasPad, 0.5f + AtlasPad) : Vector2.zero;
            Vector2 frontMax = directionalAtlas ? new Vector2(0.5f - AtlasPad, 1f - AtlasPad) : new Vector2(dim.x, dim.y);

            if (footprint == BlockFootprintShape.RoundedCylinderZ)
            {
                // Round/octagonal mega-thruster drive barrel along Z (no protruding square box corners!)
                float barrelR = Mathf.Min(dim.x, dim.y) * 0.46f;
                var barrelProfile = new List<(float r, float z, float v)>
                {
                    (0.01f, z1, 0f),
                    (barrelR * 0.88f, z1, 0.08f),
                    (barrelR, z1 - 0.35f, 0.16f),
                    (barrelR, zBodyStart + 0.35f, 0.84f),
                    (barrelR * 0.82f, zBodyStart, 0.94f),
                    (0.01f, zBodyStart, 1f)
                };
                AppendRevolvedSurface(verts, uvs, tris, barrelProfile, 16, cx, cy, sideMin, sideMax);
            }
            else
            {
                // 1. Forward Armored Drive Housing (zBodyStart .. z1) — outward-facing clockwise winding matching BuildBoxMesh
                // Front (+Z)
                AddQuad(new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), frontMin, frontMax);
                // Rear bulkhead behind bell (zBodyStart, facing -Z)
                AddQuad(new(x1, y0, zBodyStart), new(x0, y0, zBodyStart), new(x0, y1, zBodyStart), new(x1, y1, zBodyStart), sideMin, sideMax);
                // Left (-X)
                AddQuad(new(x0, y0, zBodyStart), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, zBodyStart), sideMin, sideMax);
                // Right (+X)
                AddQuad(new(x1, y0, z1), new(x1, y0, zBodyStart), new(x1, y1, zBodyStart), new(x1, y1, z1), sideMin, sideMax);
                // Top (+Y)
                AddQuad(new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, zBodyStart), new(x0, y1, zBodyStart), topMin, topMax);
                // Bottom (-Y)
                AddQuad(new(x0, y0, zBodyStart), new(x1, y0, zBodyStart), new(x1, y0, z1), new(x0, y0, z1), sideMin, sideMax);
            }

            // 2. Revolved Star Destroyer Open Curved Hemisphere Bell Shroud (outer shell -> beveled rim -> concave inner wall)
            const int segs = 24;
            var profile = new List<(float r, float z, float v)>(16);

            // Outer curved hemisphere profile (from housing collar at zSplit curving smoothly out to zLip)
            const int outerSteps = 5;
            for (int s = 0; s <= outerSteps; s++)
            {
                float t = s / (float)outerSteps;
                // Smooth quarter-ellipse/hemisphere dome flaring out toward the exhaust lip
                float angle = t * (Mathf.PI * 0.5f);
                float r = Mathf.Lerp(outerR * 0.72f, outerR, Mathf.Sin(angle));
                float z = Mathf.Lerp(zSplit + 0.04f, zLip, t);
                profile.Add((r, z, Mathf.Lerp(0f, 0.45f, t)));
            }

            // Thick beveled exhaust rim lip
            profile.Add((outerR * 0.96f, zLip - 0.025f, 0.48f));
            profile.Add((innerR * 1.03f, zLip - 0.025f, 0.51f));
            profile.Add((innerR, zLip + 0.015f, 0.54f));

            // Concave inner bell hemisphere curving deep back to the ion core throat
            const int innerSteps = 4;
            for (int s = 1; s <= innerSteps; s++)
            {
                float t = s / (float)innerSteps;
                float angle = t * (Mathf.PI * 0.5f);
                float r = Mathf.Lerp(innerR, coreR * 0.92f, 1f - Mathf.Cos(angle));
                float z = Mathf.Lerp(zLip + 0.015f, zCore, t);
                profile.Add((r, z, Mathf.Lerp(0.54f, 1.0f, t)));
            }

            AppendRevolvedSurface(verts, uvs, tris, profile, segs, cx, cy, sideMin, sideMax);

            var mesh = new Mesh { name = $"ThrusterBell_{dim.x}x{dim.y}x{dim.z}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.colors32 = CreateWhiteColors(verts.Count);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendRevolvedSurface(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<int> tris,
            List<(float r, float z, float v)> profile,
            int segs,
            float cx,
            float cy,
            Vector2 uvMin,
            Vector2 uvMax)
        {
            int ringVertCount = segs + 1;
            int baseVert = verts.Count;

            for (int p = 0; p < profile.Count; p++)
            {
                float r = profile[p].r;
                float z = profile[p].z;
                float vCoord = Mathf.Lerp(uvMin.y, uvMax.y, profile[p].v);

                for (int i = 0; i <= segs; i++)
                {
                    float uFrac = i / (float)segs;
                    float theta = uFrac * Mathf.PI * 2f;
                    float x = cx + Mathf.Cos(theta) * r;
                    float y = cy + Mathf.Sin(theta) * r;
                    verts.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2(Mathf.Lerp(uvMin.x, uvMax.x, uFrac), vCoord));
                }
            }

            for (int p = 0; p < profile.Count - 1; p++)
            {
                int rowA = baseVert + p * ringVertCount;
                int rowB = baseVert + (p + 1) * ringVertCount;
                for (int i = 0; i < segs; i++)
                {
                    int a = rowA + i;
                    int b = rowA + i + 1;
                    int c = rowB + i + 1;
                    int d = rowB + i;
                    // Consistent outward-facing winding along outer bell, rear rim, and concave inner bowl
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(a); tris.Add(d); tris.Add(c);
                }
            }
        }

        /// <summary>
        /// Attaches the glowing ice-blue inner concave bell liner and bright white-cyan central ion core
        /// hemisphere inside a thruster's open bell nozzle (shared by Editor and Combat runtime).
        /// </summary>
        public static GameObject BuildThrusterGlowVisual(
            Transform parent,
            Vector3Int dim,
            out Renderer linerRenderer,
            out Renderer coreRenderer)
        {
            EnsureThrusterGlowMaterials();

            var glowRoot = new GameObject("ThrusterGlowRoot");
            glowRoot.transform.SetParent(parent, false);

            var linerGo = new GameObject("ThrusterGlow_Liner");
            linerGo.transform.SetParent(glowRoot.transform, false);
            var linerMf = linerGo.AddComponent<MeshFilter>();
            linerMf.sharedMesh = GetOrCreateThrusterLinerMesh(dim);
            var linerMr = linerGo.AddComponent<MeshRenderer>();
            linerMr.sharedMaterial = _sharedThrusterLinerMat;
            linerMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            linerMr.receiveShadows = false;
            linerRenderer = linerMr;

            var coreGo = new GameObject("ThrusterGlow_Core");
            coreGo.transform.SetParent(glowRoot.transform, false);
            var coreMf = coreGo.AddComponent<MeshFilter>();
            coreMf.sharedMesh = GetOrCreateThrusterCoreMesh(dim);
            var coreMr = coreGo.AddComponent<MeshRenderer>();
            coreMr.sharedMaterial = _sharedThrusterCoreMat;
            coreMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            coreMr.receiveShadows = false;
            coreRenderer = coreMr;

            return glowRoot;
        }

        private static Mesh GetOrCreateThrusterLinerMesh(Vector3Int dim)
        {
            if (ThrusterLinerCache.TryGetValue(dim, out Mesh cached) && cached != null)
                return cached;

            ComputeBellDimensions(dim, out float cx, out float cy, out float zLip, out _, out _, out float innerR, out float coreR, out float zCore);

            var verts = new List<Vector3>(160);
            var uvs = new List<Vector2>(160);
            var tris = new List<int>(320);

            const int segs = 22;
            var profile = new List<(float r, float z, float v)>(6);
            const int steps = 4;
            for (int s = 0; s <= steps; s++)
            {
                float t = s / (float)steps;
                float angle = t * (Mathf.PI * 0.5f);
                // Offset slightly inside the concave metallic bell wall to prevent z-fighting
                float r = Mathf.Lerp(innerR * 0.965f, coreR * 0.96f, 1f - Mathf.Cos(angle));
                float z = Mathf.Lerp(zLip + 0.03f, zCore - 0.01f, t);
                profile.Add((r, z, t));
            }

            AppendRevolvedSurface(verts, uvs, tris, profile, segs, cx, cy, Vector2.zero, Vector2.one);

            var mesh = new Mesh { name = $"ThrusterGlowLiner_{dim.x}x{dim.y}x{dim.z}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.colors32 = CreateWhiteColors(verts.Count);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ThrusterLinerCache[dim] = mesh;
            return mesh;
        }

        private static Mesh GetOrCreateThrusterCoreMesh(Vector3Int dim)
        {
            if (ThrusterCoreCache.TryGetValue(dim, out Mesh cached) && cached != null)
                return cached;

            ComputeBellDimensions(dim, out float cx, out float cy, out _, out _, out _, out _, out float coreR, out float zCore);

            var verts = new List<Vector3>(160);
            var uvs = new List<Vector2>(160);
            var tris = new List<int>(320);

            const int segs = 20;
            var profile = new List<(float r, float z, float v)>(6);
            const int steps = 5;
            for (int s = 0; s <= steps; s++)
            {
                float t = s / (float)steps;
                float angle = t * (Mathf.PI * 0.5f);
                float r = coreR * Mathf.Cos(angle);
                float z = zCore - (coreR * 0.42f) * Mathf.Sin(angle);
                profile.Add((Mathf.Max(0.002f, r), z, t));
            }

            AppendRevolvedSurface(verts, uvs, tris, profile, segs, cx, cy, Vector2.zero, Vector2.one);

            var mesh = new Mesh { name = $"ThrusterGlowCore_{dim.x}x{dim.y}x{dim.z}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.colors32 = CreateWhiteColors(verts.Count);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ThrusterCoreCache[dim] = mesh;
            return mesh;
        }

        private static void EnsureThrusterGlowMaterials()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            if (_sharedThrusterLinerMat == null)
            {
                _sharedThrusterLinerMat = new Material(unlit) { name = "ThrusterIonBellLinerMat" };
                Color linerCol = new Color(0.42f, 0.80f, 1.0f, 1f);
                _sharedThrusterLinerMat.SetColor("_BaseColor", linerCol);
                _sharedThrusterLinerMat.SetColor("_Color", linerCol);
            }

            if (_sharedThrusterCoreMat == null)
            {
                _sharedThrusterCoreMat = new Material(unlit) { name = "ThrusterIonCoreDomeMat" };
                Color coreCol = new Color(0.92f, 0.98f, 1.0f, 1f);
                _sharedThrusterCoreMat.SetColor("_BaseColor", coreCol);
                _sharedThrusterCoreMat.SetColor("_Color", coreCol);
            }
        }

        // --- BAR-Style Large Fusion Reactor (Armored Base Platform + Containment Pylons + Plasma Sphere) ---

        private static readonly Dictionary<Vector3Int, Mesh> ReactorGlowCoreCache = new();
        private static Material _sharedReactorPlasmaMat;

        private static void ComputeLargeReactorGeometry(
            Vector3Int dim,
            out float cx,
            out float cz,
            out float platTop,
            out float sphereCenterY,
            out float sphereRadius)
        {
            cx = (dim.x - 1) * 0.5f;
            cz = (dim.z - 1) * 0.5f;
            float platHeight = Mathf.Clamp(dim.y * 0.22f, 0.38f, 0.88f);
            platTop = -0.5f + platHeight;
            float availH = (dim.y - 0.5f) - platTop;
            float maxHorizR = Mathf.Min(dim.x, dim.z) * 0.44f;
            sphereRadius = Mathf.Min(maxHorizR, availH * 0.485f);
            sphereCenterY = platTop + sphereRadius * 0.96f;
        }

        private static Mesh BuildLargeReactorPlatformAndSphereMesh(Vector3Int dim, bool useDirectionalAtlas, BlockFootprintShape footprint = BlockFootprintShape.Box)
        {
            ComputeLargeReactorGeometry(dim, out float cx, out float cz, out float platTop, out float cy, out float sphereR);

            var verts = new List<Vector3>(1024);
            var uvs = new List<Vector2>(1024);
            var tris = new List<int>(2048);

            // Atlas regions:
            // Structural metallic base/pylons -> Bottom-Right (0.5..1, 0..0.5)
            // Top deck -> Bottom-Left (0..0.5, 0..0.5)
            // Reactor containment sphere -> Top-Left (0..0.5, 0.5..1)
            Vector2 sideMin = useDirectionalAtlas ? new Vector2(0.5f + AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 sideMax = useDirectionalAtlas ? new Vector2(1f - AtlasPad, 0.5f - AtlasPad) : Vector2.one;
            Vector2 topMin = useDirectionalAtlas ? new Vector2(AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 topMax = useDirectionalAtlas ? new Vector2(0.5f - AtlasPad, 0.5f - AtlasPad) : Vector2.one;
            Vector2 coreMin = useDirectionalAtlas ? new Vector2(AtlasPad, 0.5f + AtlasPad) : Vector2.zero;
            Vector2 coreMax = useDirectionalAtlas ? new Vector2(0.5f - AtlasPad, 1f - AtlasPad) : Vector2.one;

            // 1. Base Platform (octagonal round platform when RoundedOctagon, or full square footprint for Box)
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float z0 = -0.5f, z1 = dim.z - 0.5f;
            if (footprint == BlockFootprintShape.RoundedOctagon)
            {
                float platR = Mathf.Min(dim.x, dim.z) * 0.47f;
                AppendVerticalCylinder(verts, uvs, tris, cx, cz, -0.5f, platTop, platR, platR * 0.96f, 16, sideMin, sideMax);
            }
            else
            {
                AppendAxisAlignedBox(verts, uvs, tris, x0, -0.5f, z0, x1, platTop, z1, sideMin, sideMax, topMin, topMax);
            }

            // 2. Stepped octagonal pedestal collar supporting the sphere
            float collarR = sphereR * 0.78f;
            float collarTop = platTop + sphereR * 0.24f;
            AppendVerticalCylinder(verts, uvs, tris, cx, cz, platTop - 0.02f, collarTop, collarR * 1.12f, collarR * 0.92f, 12, sideMin, sideMax);

            // 3. Four containment pylons rising from the platform to brace the sphere's equator
            float pylonW = Mathf.Clamp(Mathf.Min(dim.x, dim.z) * 0.13f, 0.20f, 0.85f);
            float pylonTop = cy + sphereR * 0.22f;
            if (footprint == BlockFootprintShape.RoundedOctagon)
            {
                // Place 4 pylons radially inside the octagonal perimeter so they never poke into missing corners
                float radialDist = Mathf.Min(dim.x, dim.z) * 0.34f;
                float hw = pylonW * 0.5f;
                for (int k = 0; k < 4; k++)
                {
                    float ang = (k * 0.5f + 0.25f) * Mathf.PI;
                    float px = cx + Mathf.Cos(ang) * radialDist;
                    float pz = cz + Mathf.Sin(ang) * radialDist;
                    AppendAxisAlignedBox(verts, uvs, tris, px - hw, platTop - 0.02f, pz - hw, px + hw, pylonTop, pz + hw, sideMin, sideMax, topMin, topMax);
                }
            }
            else
            {
                float inset = pylonW * 0.65f;
                float[] px = { x0 + inset, x1 - inset };
                float[] pz = { z0 + inset, z1 - inset };
                for (int ix = 0; ix < 2; ix++)
                {
                    for (int iz = 0; iz < 2; iz++)
                    {
                        float hw = pylonW * 0.5f;
                        AppendAxisAlignedBox(
                            verts, uvs, tris,
                            px[ix] - hw, platTop - 0.02f, pz[iz] - hw,
                            px[ix] + hw, pylonTop, pz[iz] + hw,
                            sideMin, sideMax, topMin, topMax
                        );
                    }
                }
            }

            // 4. Main Reactor Containment Sphere
            AppendUVSphere(verts, uvs, tris, new Vector3(cx, cy, cz), sphereR, 14, 22, coreMin, coreMax);

            // 5. Industrial Equatorial Containment Ring around the sphere
            float ringHalfH = sphereR * 0.11f;
            float ringR = sphereR * 1.07f;
            AppendVerticalCylinder(verts, uvs, tris, cx, cz, cy - ringHalfH, cy + ringHalfH, ringR, ringR, 18, sideMin, sideMax);

            // 6. Polar containment cap at the very top of the sphere
            float capR = sphereR * 0.34f;
            AppendVerticalCylinder(verts, uvs, tris, cx, cz, cy + sphereR * 0.84f, cy + sphereR * 1.03f, capR * 1.15f, capR * 0.72f, 12, sideMin, sideMax);

            var mesh = new Mesh { name = $"LargeReactorSphere_{dim.x}x{dim.y}x{dim.z}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.colors32 = CreateWhiteColors(verts.Count);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static GameObject BuildReactorGlowVisual(Transform parent, Vector3Int dim)
        {
            if (_sharedReactorPlasmaMat == null)
            {
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                _sharedReactorPlasmaMat = new Material(unlit) { name = "ReactorPlasmaSphereGlowMat" };
                Color col = new Color(0.22f, 0.96f, 0.84f, 1f);
                _sharedReactorPlasmaMat.SetColor("_BaseColor", col);
                _sharedReactorPlasmaMat.SetColor("_Color", col);
            }

            var go = new GameObject("ReactorPlasmaGlow");
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateReactorGlowMesh(dim);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _sharedReactorPlasmaMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private static Mesh GetOrCreateReactorGlowMesh(Vector3Int dim)
        {
            if (ReactorGlowCoreCache.TryGetValue(dim, out Mesh cached) && cached != null)
                return cached;

            ComputeLargeReactorGeometry(dim, out float cx, out float cz, out _, out float cy, out float sphereR);

            var verts = new List<Vector3>(256);
            var uvs = new List<Vector2>(256);
            var tris = new List<int>(512);

            // Two bright glowing plasma bands flanking the equatorial containment ring + upper crown ring
            float bandR = sphereR * 1.022f;
            float bandH = sphereR * 0.055f;
            float offset = sphereR * 0.24f;
            AppendVerticalCylinder(verts, uvs, tris, cx, cz, cy + offset - bandH, cy + offset + bandH, bandR * 0.97f, bandR * 0.95f, 20, Vector2.zero, Vector2.one);
            AppendVerticalCylinder(verts, uvs, tris, cx, cz, cy - offset - bandH, cy - offset + bandH, bandR * 0.95f, bandR * 0.97f, 20, Vector2.zero, Vector2.one);

            float crownY = cy + sphereR * 0.64f;
            float crownR = sphereR * 0.785f;
            AppendVerticalCylinder(verts, uvs, tris, cx, cz, crownY - bandH * 0.7f, crownY + bandH * 0.7f, crownR * 1.02f, crownR * 0.97f, 18, Vector2.zero, Vector2.one);

            var mesh = new Mesh { name = $"ReactorPlasmaGlow_{dim.x}x{dim.y}x{dim.z}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.colors32 = CreateWhiteColors(verts.Count);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ReactorGlowCoreCache[dim] = mesh;
            return mesh;
        }

        private static void AppendAxisAlignedBox(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<int> tris,
            float x0, float y0, float z0,
            float x1, float y1, float z1,
            Vector2 sideMin, Vector2 sideMax,
            Vector2 topMin, Vector2 topMax)
        {
            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uvMin, Vector2 uvMax)
            {
                int v0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(new Vector2(uvMin.x, uvMin.y));
                uvs.Add(new Vector2(uvMax.x, uvMin.y));
                uvs.Add(new Vector2(uvMax.x, uvMax.y));
                uvs.Add(new Vector2(uvMin.x, uvMax.y));
                tris.Add(v0); tris.Add(v0 + 1); tris.Add(v0 + 2);
                tris.Add(v0); tris.Add(v0 + 2); tris.Add(v0 + 3);
            }

            // Front (+Z)
            AddQuad(new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), sideMin, sideMax);
            // Back (-Z)
            AddQuad(new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0), sideMin, sideMax);
            // Left (-X)
            AddQuad(new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), sideMin, sideMax);
            // Right (+X)
            AddQuad(new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), sideMin, sideMax);
            // Top (+Y)
            AddQuad(new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(x0, y1, z0), topMin, topMax);
            // Bottom (-Y)
            AddQuad(new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1), sideMin, sideMax);
        }

        private static void AppendVerticalCylinder(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<int> tris,
            float cx, float cz,
            float y0, float y1,
            float rBottom, float rTop,
            int segs,
            Vector2 uvMin, Vector2 uvMax)
        {
            int baseV = verts.Count;
            int ringVerts = segs + 1;

            for (int i = 0; i <= segs; i++)
            {
                float uFrac = i / (float)segs;
                float theta = uFrac * Mathf.PI * 2f;
                float cos = Mathf.Cos(theta);
                float sin = Mathf.Sin(theta);
                float u = Mathf.Lerp(uvMin.x, uvMax.x, uFrac);
                verts.Add(new Vector3(cx + cos * rBottom, y0, cz + sin * rBottom));
                uvs.Add(new Vector2(u, uvMin.y));
            }
            for (int i = 0; i <= segs; i++)
            {
                float uFrac = i / (float)segs;
                float theta = uFrac * Mathf.PI * 2f;
                float cos = Mathf.Cos(theta);
                float sin = Mathf.Sin(theta);
                float u = Mathf.Lerp(uvMin.x, uvMax.x, uFrac);
                verts.Add(new Vector3(cx + cos * rTop, y1, cz + sin * rTop));
                uvs.Add(new Vector2(u, uvMax.y));
            }

            for (int i = 0; i < segs; i++)
            {
                int a = baseV + i;
                int b = baseV + i + 1;
                int c = baseV + ringVerts + i + 1;
                int d = baseV + ringVerts + i;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(a); tris.Add(d); tris.Add(c);
            }

            // Top & Bottom caps
            int topCenter = verts.Count;
            verts.Add(new Vector3(cx, y1, cz));
            uvs.Add((uvMin + uvMax) * 0.5f);
            for (int i = 0; i < segs; i++)
            {
                tris.Add(topCenter);
                tris.Add(baseV + ringVerts + i + 1);
                tris.Add(baseV + ringVerts + i);
            }

            int botCenter = verts.Count;
            verts.Add(new Vector3(cx, y0, cz));
            uvs.Add((uvMin + uvMax) * 0.5f);
            for (int i = 0; i < segs; i++)
            {
                tris.Add(botCenter);
                tris.Add(baseV + i);
                tris.Add(baseV + i + 1);
            }
        }

        private static void AppendUVSphere(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<int> tris,
            Vector3 center,
            float radius,
            int latSegs,
            int lonSegs,
            Vector2 uvMin,
            Vector2 uvMax)
        {
            int baseV = verts.Count;
            int ringVerts = lonSegs + 1;

            for (int lat = 0; lat <= latSegs; lat++)
            {
                float vFrac = lat / (float)latSegs;
                float phi = vFrac * Mathf.PI; // 0 = north pole (+Y), PI = south pole (-Y)
                float sinPhi = Mathf.Sin(phi);
                float cosPhi = Mathf.Cos(phi);
                float vCoord = Mathf.Lerp(uvMax.y, uvMin.y, vFrac);

                for (int lon = 0; lon <= lonSegs; lon++)
                {
                    float uFrac = lon / (float)lonSegs;
                    float theta = uFrac * Mathf.PI * 2f;
                    Vector3 n = new Vector3(sinPhi * Mathf.Cos(theta), cosPhi, sinPhi * Mathf.Sin(theta));
                    verts.Add(center + n * radius);
                    uvs.Add(new Vector2(Mathf.Lerp(uvMin.x, uvMax.x, uFrac), vCoord));
                }
            }

            for (int lat = 0; lat < latSegs; lat++)
            {
                int rowA = baseV + lat * ringVerts;
                int rowB = baseV + (lat + 1) * ringVerts;
                for (int lon = 0; lon < lonSegs; lon++)
                {
                    int a = rowA + lon;
                    int b = rowA + lon + 1;
                    int c = rowB + lon + 1;
                    int d = rowB + lon;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(a); tris.Add(c); tris.Add(d);
                }
            }
        }

        // =========================================================================
        // EXTERIOR CARGO / CONSTRUCTION HANGAR BAY (+Z RECESSED FORCEFIELD DOOR)
        // =========================================================================

        private static readonly Dictionary<Vector3Int, Mesh> CargoBayFieldCache = new();
        private static Material _sharedCargoBayFieldMat;

        private static void ComputeCargoBayAperture(
            Vector3Int dim,
            out float ix0, out float ix1,
            out float iy0, out float iy1,
            out float iz0, out float z1)
        {
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            z1 = dim.z - 0.5f;

            float frameX = Mathf.Clamp(dim.x * 0.16f, 0.22f, 0.42f);
            float frameY = Mathf.Clamp(dim.y * 0.16f, 0.22f, 0.38f);
            float recessDepth = Mathf.Clamp(dim.z * 0.48f, 0.55f, Mathf.Max(0.55f, dim.z - 0.45f));

            ix0 = x0 + frameX;
            ix1 = x1 - frameX;
            iy0 = y0 + frameY;
            iy1 = y1 - frameY;
            iz0 = z1 - recessDepth;
        }

        /// <summary>
        /// Builds an armored exterior Cargo/Construction Bay with a recessed hollow hangar alcove
        /// opening on the +Z front face and interior docking deck guide rails.
        /// </summary>
        private static Mesh BuildExteriorCargoBayMesh(Vector3Int dim, bool useDirectionalAtlas)
        {
            float x0 = -0.5f, x1 = dim.x - 0.5f;
            float y0 = -0.5f, y1 = dim.y - 0.5f;
            float z0 = -0.5f;
            ComputeCargoBayAperture(dim, out float ix0, out float ix1, out float iy0, out float iy1, out float iz0, out float z1);

            var verts = new List<Vector3>(256);
            var uvs = new List<Vector2>(256);
            var tris = new List<int>(384);

            Vector2 sideMin = useDirectionalAtlas ? new Vector2(0.5f + AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 sideMax = useDirectionalAtlas ? new Vector2(1f - AtlasPad, 0.5f - AtlasPad) : Vector2.one;
            Vector2 topMin = useDirectionalAtlas ? new Vector2(AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 topMax = useDirectionalAtlas ? new Vector2(0.5f - AtlasPad, 0.5f - AtlasPad) : Vector2.one;
            Vector2 doorMin = useDirectionalAtlas ? new Vector2(AtlasPad, 0.5f + AtlasPad) : Vector2.zero;
            Vector2 doorMax = useDirectionalAtlas ? new Vector2(0.5f - AtlasPad, 1f - AtlasPad) : Vector2.one;

            // 1. Solid rear core bulkhead (z0..iz0) where cargo conveyors & power cables connect
            AppendAxisAlignedBox(verts, uvs, tris, x0, y0, z0, x1, y1, iz0, sideMin, sideMax, topMin, topMax);

            // 2. Bottom hangar deck sill (z: iz0..z1)
            AppendAxisAlignedBox(verts, uvs, tris, x0, y0, iz0, x1, iy0, z1, sideMin, sideMax, doorMin, doorMax);

            // 3. Top hangar lintel (z: iz0..z1)
            AppendAxisAlignedBox(verts, uvs, tris, x0, iy1, iz0, x1, y1, z1, sideMin, sideMax, topMin, topMax);

            // 4. Left & right vertical hangar jamb walls (z: iz0..z1)
            AppendAxisAlignedBox(verts, uvs, tris, x0, iy0, iz0, ix0, iy1, z1, doorMin, doorMax, topMin, topMax);
            AppendAxisAlignedBox(verts, uvs, tris, ix1, iy0, iz0, x1, iy1, z1, doorMin, doorMax, topMin, topMax);

            // 5. Interior docking guide rails on the hangar deck floor so the +Z opening reads clearly
            float apertureW = ix1 - ix0;
            if (apertureW > 0.6f)
            {
                float railW = Mathf.Clamp(apertureW * 0.08f, 0.06f, 0.14f);
                float railH = 0.055f;
                float railInset = apertureW * 0.18f;
                AppendAxisAlignedBox(verts, uvs, tris, ix0 + railInset, iy0, iz0 + 0.04f, ix0 + railInset + railW, iy0 + railH, z1 - 0.06f, doorMin, doorMax, doorMin, doorMax);
                AppendAxisAlignedBox(verts, uvs, tris, ix1 - railInset - railW, iy0, iz0 + 0.04f, ix1 - railInset, iy0 + railH, z1 - 0.06f, doorMin, doorMax, doorMin, doorMax);
            }

            var mesh = new Mesh { name = $"ExteriorCargoBay_{dim.x}x{dim.y}x{dim.z}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.colors32 = CreateWhiteColors(verts.Count);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static GameObject BuildCargoBayForcefieldVisual(Transform parent, Vector3Int dim)
        {
            if (_sharedCargoBayFieldMat == null)
            {
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                _sharedCargoBayFieldMat = new Material(unlit) { name = "CargoBayForcefieldMat" };
                _sharedCargoBayFieldMat.SetFloat("_Surface", 1f);
                _sharedCargoBayFieldMat.SetFloat("_Blend", 0f);
                _sharedCargoBayFieldMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _sharedCargoBayFieldMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _sharedCargoBayFieldMat.SetFloat("_ZWrite", 0f);
                _sharedCargoBayFieldMat.SetFloat("_Cull", 0f);
                _sharedCargoBayFieldMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _sharedCargoBayFieldMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                Color col = new Color(0.14f, 0.88f, 0.98f, 0.42f);
                _sharedCargoBayFieldMat.SetColor("_BaseColor", col);
                _sharedCargoBayFieldMat.SetColor("_Color", col);
            }

            var go = new GameObject("CargoBayForcefield");
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateCargoBayFieldMesh(dim);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _sharedCargoBayFieldMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private static Mesh GetOrCreateCargoBayFieldMesh(Vector3Int dim)
        {
            if (CargoBayFieldCache.TryGetValue(dim, out Mesh cached) && cached != null)
                return cached;

            ComputeCargoBayAperture(dim, out float ix0, out float ix1, out float iy0, out float iy1, out _, out float z1);
            float zField = z1 - 0.10f;

            Vector3[] verts =
            {
                new(ix0, iy0, zField),
                new(ix1, iy0, zField),
                new(ix1, iy1, zField),
                new(ix0, iy1, zField)
            };
            Vector2[] uvs = { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
            int[] tris = { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 }; // Double-sided atmospheric barrier

            var mesh = new Mesh { name = $"CargoBayForcefield_{dim.x}x{dim.y}x{dim.z}" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors32 = CreateWhiteColors(4);
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            CargoBayFieldCache[dim] = mesh;
            return mesh;
        }

        // =========================================================================
        // CUSTOM NON-BOX VOXEL FOOTPRINT MESHES (Star3D, PlusCross3D, TShape, HFrame)
        // =========================================================================

        /// <summary>
        /// Builds a clean, face-culled 3D voxel shell matching the exact occupied cells of a non-box
        /// BlockFootprintShape (e.g. 3x3x3 Star with missing corners, 3D Plus Cross, T-Manifold, H-Frame).
        /// </summary>
        private static Mesh BuildCustomVoxelFootprintMesh(Vector3Int dim, BlockFootprintShape shape, bool useDirectionalAtlas)
        {
            var verts = new List<Vector3>(256);
            var uvs = new List<Vector2>(256);
            var tris = new List<int>(384);

            Vector2 frontMin = useDirectionalAtlas ? new Vector2(AtlasPad, 0.5f + AtlasPad) : Vector2.zero;
            Vector2 frontMax = useDirectionalAtlas ? new Vector2(0.5f - AtlasPad, 1f - AtlasPad) : Vector2.one;
            Vector2 backMin  = useDirectionalAtlas ? new Vector2(0.5f + AtlasPad, 0.5f + AtlasPad) : Vector2.zero;
            Vector2 backMax  = useDirectionalAtlas ? new Vector2(1f - AtlasPad, 1f - AtlasPad) : Vector2.one;
            Vector2 topMin   = useDirectionalAtlas ? new Vector2(AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 topMax   = useDirectionalAtlas ? new Vector2(0.5f - AtlasPad, 0.5f - AtlasPad) : Vector2.one;
            Vector2 sideMin  = useDirectionalAtlas ? new Vector2(0.5f + AtlasPad, AtlasPad) : Vector2.zero;
            Vector2 sideMax  = useDirectionalAtlas ? new Vector2(1f - AtlasPad, 0.5f - AtlasPad) : Vector2.one;

            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uvMin, Vector2 uvMax)
            {
                int v0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(new Vector2(uvMin.x, uvMin.y));
                uvs.Add(new Vector2(uvMax.x, uvMin.y));
                uvs.Add(new Vector2(uvMax.x, uvMax.y));
                uvs.Add(new Vector2(uvMin.x, uvMax.y));
                tris.Add(v0); tris.Add(v0 + 1); tris.Add(v0 + 2);
                tris.Add(v0); tris.Add(v0 + 2); tris.Add(v0 + 3);
            }

            for (int x = 0; x < dim.x; x++)
            {
                for (int y = 0; y < dim.y; y++)
                {
                    for (int z = 0; z < dim.z; z++)
                    {
                        if (!GridMath.IsLocalCellOccupied(x, y, z, dim, shape)) continue;

                        float x0 = x - 0.5f, x1 = x + 0.5f;
                        float y0 = y - 0.5f, y1 = y + 0.5f;
                        float z0 = z - 0.5f, z1 = z + 0.5f;

                        // Emit only exposed exterior faces (shared internal faces are culled)
                        if (!GridMath.IsLocalCellOccupied(x, y, z + 1, dim, shape))
                            AddQuad(new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), frontMin, frontMax);
                        if (!GridMath.IsLocalCellOccupied(x, y, z - 1, dim, shape))
                            AddQuad(new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0), backMin, backMax);
                        if (!GridMath.IsLocalCellOccupied(x - 1, y, z, dim, shape))
                            AddQuad(new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), sideMin, sideMax);
                        if (!GridMath.IsLocalCellOccupied(x + 1, y, z, dim, shape))
                            AddQuad(new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), sideMin, sideMax);
                        if (!GridMath.IsLocalCellOccupied(x, y + 1, z, dim, shape))
                            AddQuad(new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(x0, y1, z0), topMin, topMax);
                        if (!GridMath.IsLocalCellOccupied(x, y - 1, z, dim, shape))
                            AddQuad(new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1), sideMin, sideMax);
                    }
                }
            }

            var mesh = new Mesh { name = $"CustomVoxel_{shape}_{dim.x}x{dim.y}x{dim.z}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.colors32 = CreateWhiteColors(verts.Count);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}