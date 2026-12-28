using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    public enum SymmetryMode
    {
        Off = 0,
        XZero = 1,  // Mirror plane at axis = 0.0 (odd width; cell 0 is centerline / single middle)
        XHalf = 2   // Mirror plane at axis = 0.5 (even width; cell 0 mirrors to cell 1 / double middle)
    }

    public struct SymmetryConfig
    {
        public SymmetryMode XMode;
        public SymmetryMode YMode;
        public bool MirrorZ;

        public bool MirrorX => XMode != SymmetryMode.Off;
        public bool MirrorY => YMode != SymmetryMode.Off;
        public bool HasAnyMirror => MirrorX || MirrorY || MirrorZ;
    }

    public struct MirroredPlacement
    {
        public bool HasMirror;
        public bool OverlapsPrimary;
        public bool IsSelfSymmetric;
        public bool IsMirrored;
        public BlockDefinitionSO Definition;
        public Vector3Int Origin;
        public Int3 Rotation;
    }

    public static class SymmetryHelper
    {
        public static float GetMirrorPlaneWorldOffset(SymmetryMode mode, float gridScale)
        {
            return mode == SymmetryMode.XHalf ? 0.5f * gridScale : 0f;
        }

        public static float GetMirrorPlaneWorldX(SymmetryMode mode, float gridScale)
        {
            return GetMirrorPlaneWorldOffset(mode, gridScale);
        }

        public static Vector3Int MirrorCell(Vector3Int cell, SymmetryMode mode)
        {
            if (mode == SymmetryMode.Off) return cell;
            int mirrorSum = mode == SymmetryMode.XHalf ? 1 : 0;
            return new Vector3Int(mirrorSum - cell.x, cell.y, cell.z);
        }

        public static Vector3Int MirrorCellAxes(Vector3Int cell, bool flipX, bool flipY, bool flipZ, bool xHalf, bool yHalf = false)
        {
            int x = flipX ? ((xHalf ? 1 : 0) - cell.x) : cell.x;
            int y = flipY ? ((yHalf ? 1 : 0) - cell.y) : cell.y;
            int z = flipZ ? -cell.z : cell.z;
            return new Vector3Int(x, y, z);
        }

        public static List<Vector3Int> GetAllMirroredCells(Vector3Int cell, SymmetryConfig config)
        {
            var result = new List<Vector3Int>(7);
            if (!config.HasAnyMirror) return result;

            bool xHalf = config.XMode == SymmetryMode.XHalf;
            bool yHalf = config.YMode == SymmetryMode.XHalf;
            var seen = new HashSet<Vector3Int> { cell };

            for (int mask = 1; mask < 8; mask++)
            {
                bool fx = (mask & 1) != 0;
                bool fy = (mask & 2) != 0;
                bool fz = (mask & 4) != 0;
                if (fx && !config.MirrorX) continue;
                if (fy && !config.MirrorY) continue;
                if (fz && !config.MirrorZ) continue;

                Vector3Int mc = MirrorCellAxes(cell, fx, fy, fz, xHalf, yHalf);
                if (seen.Add(mc)) result.Add(mc);
            }
            return result;
        }

        public static bool IsChiralBlock(BlockDefinitionSO def)
        {
            return def != null
                   && def.Category == BlockCategory.Slope
                   && (def.SlopeShape == SlopeShape.CornerPyramid || def.SlopeShape == SlopeShape.InvertedCornerPyramid)
                   && def.MirroredVariant == null;
        }

        public static Int3 MirrorRotation(BlockDefinitionSO def, Int3 rotation)
        {
            return MirrorRotationAxes(def, rotation, flipX: true, flipY: false, flipZ: false, sourceMirrored: false, out _);
        }

        public static Int3 MirrorRotationAxes(
            BlockDefinitionSO def,
            Int3 rotation,
            bool flipX,
            bool flipY,
            bool flipZ,
            bool sourceMirrored,
            out bool resultMirrored)
        {
            Quaternion q = rotation.ToQuaternion();
            Vector3 right = RoundToAxis(q * Vector3.right);
            Vector3 up = RoundToAxis(q * Vector3.up);
            Vector3 forward = RoundToAxis(q * Vector3.forward);

            Vector3 Reflect(Vector3 v) => new Vector3(
                flipX ? -v.x : v.x,
                flipY ? -v.y : v.y,
                flipZ ? -v.z : v.z
            );

            bool isReflectionOdd = (flipX ? 1 : 0) + (flipY ? 1 : 0) + (flipZ ? 1 : 0) == 1
                                   || (flipX && flipY && flipZ);

            resultMirrored = sourceMirrored;

            Vector3 mRight = Reflect(right);
            Vector3 mUp = Reflect(up);
            Vector3 mForward = Reflect(forward);

            if (isReflectionOdd)
            {
                if (IsChiralBlock(def))
                {
                    // Chiral 3D tetrahedron (CornerPyramid) CANNOT be mirrored by any pure SO(3) rotation alone:
                    // toggle its local-X mirrored mesh flag and negate mRight so det([mRight, mUp, mForward]) = +1,
                    // yielding an EXACT 3D reflection across X, Y, Z, and all combined mirror planes!
                    resultMirrored = !sourceMirrored;
                    mRight = Vector3.Cross(mUp, mForward);
                }
                else if (def != null && def.Category == BlockCategory.Slope && def.MirroredVariant == null)
                {
                    if (def.SlopeShape == SlopeShape.ArrowheadTriangle)
                    {
                        // ArrowheadTriangle is symmetric along local Y: preserve mRight and mForward.
                        mUp = Vector3.Cross(mForward, mRight);
                    }
                    else
                    {
                        // Standard Wedge is symmetric along local Z: preserve mRight and mUp.
                        mForward = Vector3.Cross(mRight, mUp);
                    }
                }
                else
                {
                    // Standard blocks (Hull, Engine, Cockpit, Turret) are symmetric across local X:
                    // preserve mForward and mUp, letting local Right flip cleanly.
                    mRight = Vector3.Cross(mUp, mForward);
                }
            }

            if (mForward.sqrMagnitude < 0.01f || mUp.sqrMagnitude < 0.01f)
                return rotation.NormalizedRotation90();

            Quaternion mirroredQ = Quaternion.LookRotation(mForward, mUp);
            Vector3 euler = mirroredQ.eulerAngles;
            return new Int3(
                Mathf.RoundToInt(euler.x),
                Mathf.RoundToInt(euler.y),
                Mathf.RoundToInt(euler.z)
            ).NormalizedRotation90();
        }

        /// <summary>
        /// Computes all mirrored placements across every active combination of X, Y, and Z mirror planes (up to 7 copies).
        /// </summary>
        public static List<MirroredPlacement> ComputeAllMirrors(
            BlockDefinitionSO def,
            Vector3Int origin,
            Int3 rotation,
            SymmetryConfig config,
            bool sourceMirrored = false)
        {
            var results = new List<MirroredPlacement>(7);
            if (!config.HasAnyMirror || def == null) return results;

            bool xHalf = config.XMode == SymmetryMode.XHalf;
            bool yHalf = config.YMode == SymmetryMode.XHalf;
            var origCells = new List<Vector3Int>(def.Dimensions.x * def.Dimensions.y * def.Dimensions.z);
            GridMath.GetOccupiedCells(origin, def.Dimensions, rotation, origCells);
            var origSet = new HashSet<Vector3Int>(origCells);
            var seenOrigins = new HashSet<(Vector3Int, Int3, bool)> { (origin, rotation.NormalizedRotation90(), sourceMirrored) };

            for (int mask = 1; mask < 8; mask++)
            {
                bool fx = (mask & 1) != 0;
                bool fy = (mask & 2) != 0;
                bool fz = (mask & 4) != 0;
                if (fx && !config.MirrorX) continue;
                if (fy && !config.MirrorY) continue;
                if (fz && !config.MirrorZ) continue;

                BlockDefinitionSO mirrorDef = (fx && !fy && !fz && def.MirroredVariant != null) ? def.MirroredVariant : def;
                Int3 mirrorRot = MirrorRotationAxes(def, rotation, fx, fy, fz, sourceMirrored, out bool mirrorFlipped);

                Vector3Int mirroredMin = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
                int overlapCount = 0;
                for (int i = 0; i < origCells.Count; i++)
                {
                    Vector3Int mc = MirrorCellAxes(origCells[i], fx, fy, fz, xHalf, yHalf);
                    mirroredMin = Vector3Int.Min(mirroredMin, mc);
                    if (origSet.Contains(mc)) overlapCount++;
                }

                if (overlapCount == origCells.Count) continue; // Self-symmetric on this plane

                var localOffsets = new List<Vector3Int>(mirrorDef.Dimensions.x * mirrorDef.Dimensions.y * mirrorDef.Dimensions.z);
                GridMath.GetOccupiedCells(Vector3Int.zero, mirrorDef.Dimensions, mirrorRot, localOffsets);
                Vector3Int localMin = localOffsets[0];
                for (int i = 1; i < localOffsets.Count; i++)
                    localMin = Vector3Int.Min(localMin, localOffsets[i]);

                Vector3Int mirrorOrigin = mirroredMin - localMin;
                if (!seenOrigins.Add((mirrorOrigin, mirrorRot, mirrorFlipped))) continue;

                results.Add(new MirroredPlacement
                {
                    HasMirror = true,
                    OverlapsPrimary = overlapCount > 0,
                    IsSelfSymmetric = false,
                    IsMirrored = mirrorFlipped,
                    Definition = mirrorDef,
                    Origin = mirrorOrigin,
                    Rotation = mirrorRot
                });
            }

            return results;
        }

        public static MirroredPlacement ComputeMirror(
            BlockDefinitionSO def,
            Vector3Int origin,
            Int3 rotation,
            SymmetryMode mode)
        {
            var list = ComputeAllMirrors(def, origin, rotation, new SymmetryConfig { XMode = mode });
            return list.Count > 0 ? list[0] : new MirroredPlacement { HasMirror = false };
        }

        public static List<PlacedBlockInstance> FindAllMirroredBlocks(ShipGrid grid, PlacedBlockInstance block, SymmetryConfig config)
        {
            var results = new List<PlacedBlockInstance>(7);
            if (grid == null || block == null || !config.HasAnyMirror || block.OccupiedCells.Length == 0)
                return results;

            var seen = new HashSet<PlacedBlockInstance> { block };
            List<Vector3Int> mirroredCells = GetAllMirroredCells(block.OccupiedCells[0], config);
            for (int i = 0; i < mirroredCells.Count; i++)
            {
                if (grid.TryGetBlockAt(mirroredCells[i], out PlacedBlockInstance cand) && seen.Add(cand))
                {
                    results.Add(cand);
                }
            }
            return results;
        }

        public static PlacedBlockInstance FindMirroredBlock(ShipGrid grid, PlacedBlockInstance block, SymmetryMode mode)
        {
            var list = FindAllMirroredBlocks(grid, block, new SymmetryConfig { XMode = mode });
            return list.Count > 0 ? list[0] : null;
        }

        private static Vector3 RoundToAxis(Vector3 v) => new Vector3(
            Mathf.Round(v.x),
            Mathf.Round(v.y),
            Mathf.Round(v.z)
        );
    }
}
