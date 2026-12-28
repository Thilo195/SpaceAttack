using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    public static class GridMath
    {
        /// <summary>
        /// Grid cell (x, y, z) has its center at world position (x, y, z) * gridScale.
        /// </summary>
        public static Vector3 GridToWorld(Vector3Int cell, float gridScale = 1f)
        {
            return new Vector3(cell.x * gridScale, cell.y * gridScale, cell.z * gridScale);
        }

        public static Vector3Int WorldToGrid(Vector3 worldPos, float gridScale = 1f)
        {
            return new Vector3Int(
                Mathf.RoundToInt(worldPos.x / gridScale),
                Mathf.RoundToInt(worldPos.y / gridScale),
                Mathf.RoundToInt(worldPos.z / gridScale)
            );
        }

        /// <summary>
        /// Rotates an orthogonal 90-degree rotation around a world axis and snaps back to exact Int3 angles.
        /// Eliminates gimbal lock and floating-point drift across repeated rotations.
        /// </summary>
        public static Int3 Rotate90(Int3 currentRotation, Vector3 worldAxis, float degrees = 90f)
        {
            Quaternion current = currentRotation.ToQuaternion();
            Quaternion rotated = Quaternion.AngleAxis(degrees, worldAxis) * current;
            Vector3 euler = rotated.eulerAngles;
            return new Int3(
                Mathf.RoundToInt(euler.x),
                Mathf.RoundToInt(euler.y),
                Mathf.RoundToInt(euler.z)
            ).NormalizedRotation90();
        }

        /// <summary>
        /// Returns true if local cell (x, y, z) inside [0..dim-1] is occupied for the given BlockFootprintShape.
        /// Single source of truth used by placement, symmetry, validation, feed ports, and procedural meshes.
        /// </summary>
        public static bool IsLocalCellOccupied(int x, int y, int z, Vector3Int dimensions, BlockFootprintShape shape)
        {
            if (x < 0 || x >= dimensions.x || y < 0 || y >= dimensions.y || z < 0 || z >= dimensions.z)
                return false;

            switch (shape)
            {
                case BlockFootprintShape.Star3D:
                {
                    bool edgeX = (x == 0 || x == dimensions.x - 1) && dimensions.x >= 3;
                    bool edgeY = (y == 0 || y == dimensions.y - 1) && dimensions.y >= 3;
                    bool edgeZ = (z == 0 || z == dimensions.z - 1) && dimensions.z >= 3;
                    // Remove all 8 outer corners of the bounding cube -> 19-voxel 3D star!
                    return !(edgeX && edgeY && edgeZ);
                }

                case BlockFootprintShape.PlusCross3D:
                {
                    int cx = dimensions.x / 2;
                    int cy = dimensions.y / 2;
                    int cz = dimensions.z / 2;
                    int centeredAxes = (x == cx ? 1 : 0) + (y == cy ? 1 : 0) + (z == cz ? 1 : 0);
                    return centeredAxes >= 2;
                }

                case BlockFootprintShape.TShape:
                {
                    int cx = dimensions.x / 2;
                    return z == dimensions.z - 1 || x == cx;
                }

                case BlockFootprintShape.HFrame:
                {
                    int cz = dimensions.z / 2;
                    return x == 0 || x == dimensions.x - 1 || z == cz;
                }

                case BlockFootprintShape.RoundedOctagon:
                {
                    if (dimensions.x < 3 || dimensions.z < 3) return true;
                    float cx = (dimensions.x - 1) * 0.5f;
                    float cz = (dimensions.z - 1) * 0.5f;
                    float rx = dimensions.x * 0.5f;
                    float rz = dimensions.z * 0.5f;
                    return (Mathf.Abs(x - cx) / rx) + (Mathf.Abs(z - cz) / rz) <= 1.32f;
                }

                case BlockFootprintShape.RoundedCylinderZ:
                {
                    if (dimensions.x < 3 || dimensions.y < 3) return true;
                    float cx = (dimensions.x - 1) * 0.5f;
                    float cy = (dimensions.y - 1) * 0.5f;
                    float rx = dimensions.x * 0.5f;
                    float ry = dimensions.y * 0.5f;
                    return (Mathf.Abs(x - cx) / rx) + (Mathf.Abs(y - cy) / ry) <= 1.32f;
                }

                default:
                    return true;
            }
        }

        /// <summary>
        /// Returns all world grid cells occupied by a block of the given dimensions and footprint shape placed at origin with rotation.
        /// Convention: local cell (0,0,0) is the block's anchor pivot; cells span [0..dim-1] on each axis.
        /// </summary>
        public static void GetOccupiedCells(
            Vector3Int origin,
            Vector3Int dimensions,
            Int3 rotation,
            List<Vector3Int> results,
            BlockFootprintShape shape = BlockFootprintShape.Box)
        {
            results.Clear();
            Quaternion q = rotation.ToQuaternion();

            for (int x = 0; x < dimensions.x; x++)
            {
                for (int y = 0; y < dimensions.y; y++)
                {
                    for (int z = 0; z < dimensions.z; z++)
                    {
                        if (shape != BlockFootprintShape.Box && !IsLocalCellOccupied(x, y, z, dimensions, shape))
                            continue;

                        Vector3 rotatedOffset = q * new Vector3(x, y, z);
                        Vector3Int offset = new Vector3Int(
                            Mathf.RoundToInt(rotatedOffset.x),
                            Mathf.RoundToInt(rotatedOffset.y),
                            Mathf.RoundToInt(rotatedOffset.z)
                        );
                        results.Add(origin + offset);
                    }
                }
            }
        }

        public static void GetOccupiedCells(
            Vector3Int origin,
            BlockDefinitionSO def,
            Int3 rotation,
            List<Vector3Int> results)
        {
            if (def == null) { results.Clear(); return; }
            GetOccupiedCells(origin, def.Dimensions, rotation, results, def.FootprintShape);
        }

        public static Vector3Int[] GetOccupiedCellsArray(
            Vector3Int origin,
            Vector3Int dimensions,
            Int3 rotation,
            BlockFootprintShape shape = BlockFootprintShape.Box)
        {
            var list = new List<Vector3Int>(dimensions.x * dimensions.y * dimensions.z);
            GetOccupiedCells(origin, dimensions, rotation, list, shape);
            return list.ToArray();
        }

        public static Vector3Int[] GetOccupiedCellsArray(Vector3Int origin, BlockDefinitionSO def, Int3 rotation)
        {
            if (def == null) return System.Array.Empty<Vector3Int>();
            return GetOccupiedCellsArray(origin, def.Dimensions, rotation, def.FootprintShape);
        }

        /// <summary>
        /// Returns the first world grid cell actually occupied by a block (important for non-box
        /// shapes like Star3D / RoundedOctagon where local (0,0,0) is an empty missing corner).
        /// </summary>
        public static Vector3Int GetFirstOccupiedCell(Vector3Int origin, BlockDefinitionSO def, Int3 rotation)
        {
            if (def == null || def.FootprintShape == BlockFootprintShape.Box)
                return origin;

            Vector3Int dim = def.Dimensions;
            Quaternion q = rotation.ToQuaternion();
            for (int x = 0; x < dim.x; x++)
            {
                for (int y = 0; y < dim.y; y++)
                {
                    for (int z = 0; z < dim.z; z++)
                    {
                        if (!IsLocalCellOccupied(x, y, z, dim, def.FootprintShape)) continue;
                        Vector3 rot = q * new Vector3(x, y, z);
                        return origin + new Vector3Int(
                            Mathf.RoundToInt(rot.x),
                            Mathf.RoundToInt(rot.y),
                            Mathf.RoundToInt(rot.z));
                    }
                }
            }
            return origin;
        }

        /// <summary>
        /// For turreted weapons with a Gun Base (HasGunBase == true) and large sphere-on-platform Reactors,
        /// returns only the lower local y == 0 flat basement layer cells (respecting FootprintShape)
        /// where power cables, conduits, fuel pipes, ammo conveyors, and hubs connect.
        /// For all other blocks, returns the full occupied cells array.
        /// </summary>
        public static Vector3Int[] GetFeedPortCells(Vector3Int origin, BlockDefinitionSO def, Int3 rotation, Vector3Int[] fullCells)
        {
            if (def != null && def.Dimensions.y > 1 && (def.HasGunBase || ProceduralBlockMesh.IsLargeSphereReactor(def)))
            {
                return GetOccupiedCellsArray(origin, new Vector3Int(def.Dimensions.x, 1, def.Dimensions.z), rotation, def.FootprintShape);
            }
            return fullCells;
        }

        /// <summary>
        /// Computes the block anchor origin so that a rotated multi-cell block sits flush against
        /// the clicked surface without overlapping the clicked block.
        /// </summary>
        public static Vector3Int CalculateFlushOrigin(
            Vector3Int adjacentCell,
            Vector3Int surfaceNormal,
            Vector3Int dimensions,
            Int3 rotation,
            BlockFootprintShape shape = BlockFootprintShape.Box)
        {
            var offsets = new List<Vector3Int>(dimensions.x * dimensions.y * dimensions.z);
            GetOccupiedCells(Vector3Int.zero, dimensions, rotation, offsets, shape);
            if (offsets.Count == 0) return adjacentCell;

            Vector3Int min = offsets[0];
            Vector3Int max = offsets[0];
            for (int i = 1; i < offsets.Count; i++)
            {
                min = Vector3Int.Min(min, offsets[i]);
                max = Vector3Int.Max(max, offsets[i]);
            }

            Vector3Int shift = Vector3Int.zero;
            if (surfaceNormal.x > 0) shift.x = -min.x;
            else if (surfaceNormal.x < 0) shift.x = -max.x;

            if (surfaceNormal.y > 0) shift.y = -min.y;
            else if (surfaceNormal.y < 0) shift.y = -max.y;

            if (surfaceNormal.z > 0) shift.z = -min.z;
            else if (surfaceNormal.z < 0) shift.z = -max.z;

            return adjacentCell + shift;
        }

        /// <summary>
        /// Converts any raycast hit normal (including angled slope faces) into its dominant cardinal grid normal.
        /// </summary>
        public static Vector3Int ToCardinalNormal(Vector3 normal)
        {
            float ax = Mathf.Abs(normal.x);
            float ay = Mathf.Abs(normal.y);
            float az = Mathf.Abs(normal.z);

            if (ax >= ay && ax >= az)
                return new Vector3Int(normal.x >= 0f ? 1 : -1, 0, 0);
            if (ay >= ax && ay >= az)
                return new Vector3Int(0, normal.y >= 0f ? 1 : -1, 0);
            return new Vector3Int(0, 0, normal.z >= 0f ? 1 : -1);
        }
    }
}