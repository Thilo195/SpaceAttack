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
        /// Returns all world grid cells occupied by a block of the given dimensions placed at origin with rotation.
        /// Convention: local cell (0,0,0) is the block's anchor pivot; cells span [0..dim-1] on each axis.
        /// </summary>
        public static void GetOccupiedCells(
            Vector3Int origin,
            Vector3Int dimensions,
            Int3 rotation,
            List<Vector3Int> results)
        {
            results.Clear();
            Quaternion q = rotation.ToQuaternion();

            for (int x = 0; x < dimensions.x; x++)
            {
                for (int y = 0; y < dimensions.y; y++)
                {
                    for (int z = 0; z < dimensions.z; z++)
                    {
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

        public static Vector3Int[] GetOccupiedCellsArray(Vector3Int origin, Vector3Int dimensions, Int3 rotation)
        {
            var list = new List<Vector3Int>(dimensions.x * dimensions.y * dimensions.z);
            GetOccupiedCells(origin, dimensions, rotation, list);
            return list.ToArray();
        }

        /// <summary>
        /// For turreted weapons with a Gun Base (HasGunBase == true) and large sphere-on-platform Reactors,
        /// returns only the lower local y == 0 flat basement layer cells where power cables, conduits,
        /// fuel pipes, ammo conveyors, and hubs connect.
        /// For all other blocks, returns the full occupied cells array.
        /// </summary>
        public static Vector3Int[] GetFeedPortCells(Vector3Int origin, BlockDefinitionSO def, Int3 rotation, Vector3Int[] fullCells)
        {
            if (def != null && def.Dimensions.y > 1 && (def.HasGunBase || ProceduralBlockMesh.IsLargeSphereReactor(def)))
            {
                return GetOccupiedCellsArray(origin, new Vector3Int(def.Dimensions.x, 1, def.Dimensions.z), rotation);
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
            Int3 rotation)
        {
            var offsets = new List<Vector3Int>(dimensions.x * dimensions.y * dimensions.z);
            GetOccupiedCells(Vector3Int.zero, dimensions, rotation, offsets);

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