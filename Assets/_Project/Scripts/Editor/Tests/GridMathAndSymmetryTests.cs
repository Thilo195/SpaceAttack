using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class GridMathAndSymmetryTests
    {
        private readonly List<Object> _createdAssets = new();

        [TearDown]
        public void TearDown()
        {
            foreach (Object obj in _createdAssets)
            {
                if (obj != null) Object.DestroyImmediate(obj);
            }
            _createdAssets.Clear();
        }

        private BlockDefinitionSO MakeDef(string id, Vector3Int dims, BlockCategory cat = BlockCategory.Hull, SlopeShape slope = SlopeShape.Wedge, bool hasGunBase = false)
        {
            var d = ScriptableObject.CreateInstance<BlockDefinitionSO>();
            d.BlockId = id;
            d.DisplayName = id;
            d.Dimensions = dims;
            d.Category = cat;
            d.SlopeShape = slope;
            d.HasGunBase = hasGunBase;
            _createdAssets.Add(d);
            return d;
        }

        [Test]
        public void GridToWorld_And_WorldToGrid_RoundTripWithNegativeCoordinates()
        {
            Vector3Int[] samples =
            {
                Vector3Int.zero,
                new Vector3Int(5, -12, 3),
                new Vector3Int(-14, -7, -20)
            };

            foreach (float scale in new[] { 1f, 2f, 0.5f })
            {
                foreach (Vector3Int cell in samples)
                {
                    Vector3 world = GridMath.GridToWorld(cell, scale);
                    Vector3Int back = GridMath.WorldToGrid(world, scale);
                    Assert.AreEqual(cell, back, $"Round-trip failed for {cell} at scale {scale}");
                }
            }
        }

        [Test]
        public void Rotate90_FourStepsReturnToIdentityOnAllAxes()
        {
            Vector3[] axes = { Vector3.up, Vector3.right, Vector3.forward };
            foreach (Vector3 axis in axes)
            {
                Int3 rot = Int3.Zero;
                for (int step = 0; step < 4; step++)
                    rot = GridMath.Rotate90(rot, axis, 90f);

                Assert.AreEqual(Quaternion.identity.eulerAngles, rot.ToQuaternion().eulerAngles, $"4x +90° around {axis} should return to identity.");

                Int3 back = GridMath.Rotate90(GridMath.Rotate90(Int3.Zero, axis, 90f), axis, -90f);
                Assert.AreEqual(Int3.Zero, back);
            }
        }

        [Test]
        public void GetOccupiedCells_MultiCellRotatedBlock_HasExactVolumeAndCells()
        {
            var cells = new List<Vector3Int>();
            GridMath.GetOccupiedCells(new Vector3Int(10, -5, 2), new Vector3Int(2, 1, 1), new Int3(0, 90, 0), cells);

            Assert.AreEqual(2, cells.Count);
            Assert.Contains(new Vector3Int(10, -5, 2), cells);
            // +X rotated +90 deg around +Y maps to -Z
            Assert.Contains(new Vector3Int(10, -5, 1), cells);

            Vector3Int[] cube2 = GridMath.GetOccupiedCellsArray(Vector3Int.zero, new Vector3Int(2, 2, 2), Int3.Zero);
            Assert.AreEqual(8, cube2.Length);
        }

        [Test]
        public void CalculateFlushOrigin_PlacesMultiCellBlockFlushAgainstAllNormals()
        {
            Vector3Int dims = new Vector3Int(2, 2, 1);
            // Clicking +X face of cell (0,0,0) -> adjacent cell is (1,0,0); block occupies x=[1..2]
            Vector3Int originPosX = GridMath.CalculateFlushOrigin(new Vector3Int(1, 0, 0), Vector3Int.right, dims, Int3.Zero);
            Assert.AreEqual(new Vector3Int(1, 0, 0), originPosX);

            // Clicking -X face of cell (0,0,0) -> adjacent cell is (-1,0,0); block must occupy x=[-2..-1] so origin.x = -2
            Vector3Int originNegX = GridMath.CalculateFlushOrigin(new Vector3Int(-1, 0, 0), Vector3Int.left, dims, Int3.Zero);
            Assert.AreEqual(new Vector3Int(-2, 0, 0), originNegX);

            // Clicking -Y face of cell (0,0,0) -> adjacent cell is (0,-1,0); block must occupy y=[-2..-1] so origin.y = -2
            Vector3Int originNegY = GridMath.CalculateFlushOrigin(new Vector3Int(0, -1, 0), Vector3Int.down, dims, Int3.Zero);
            Assert.AreEqual(new Vector3Int(0, -2, 0), originNegY);
        }

        [Test]
        public void GetFeedPortCells_GunBaseReturnsBottomLayerOnly()
        {
            BlockDefinitionSO turret = MakeDef("turret_test", new Vector3Int(3, 4, 3), BlockCategory.Weapon, hasGunBase: true);
            Vector3Int[] allCells = GridMath.GetOccupiedCellsArray(Vector3Int.zero, turret.Dimensions, Int3.Zero);
            Vector3Int[] feedCells = GridMath.GetFeedPortCells(Vector3Int.zero, turret, Int3.Zero, allCells);

            Assert.AreEqual(36, allCells.Length);
            Assert.AreEqual(9, feedCells.Length, "3x4x3 gun with HasGunBase should only feed through its 3x1x3 bottom base.");
            foreach (Vector3Int c in feedCells)
                Assert.AreEqual(0, c.y);

            BlockDefinitionSO largeReactor = MakeDef("reactor_3x3x3", new Vector3Int(3, 3, 3), BlockCategory.Reactor);
            Vector3Int[] rAll = GridMath.GetOccupiedCellsArray(Vector3Int.zero, largeReactor.Dimensions, Int3.Zero);
            Vector3Int[] rFeed = GridMath.GetFeedPortCells(Vector3Int.zero, largeReactor, Int3.Zero, rAll);
            Assert.AreEqual(27, rAll.Length);
            Assert.AreEqual(9, rFeed.Length, "Large sphere reactor must only connect cables/conduits/fuel on its flat y==0 basement.");
            foreach (Vector3Int c in rFeed)
                Assert.AreEqual(0, c.y);
        }

        [Test]
        public void ToCardinalNormal_SnapsAngledVectorsToDominantAxis()
        {
            Assert.AreEqual(Vector3Int.up, GridMath.ToCardinalNormal(new Vector3(0.2f, 0.9f, -0.1f)));
            Assert.AreEqual(Vector3Int.left, GridMath.ToCardinalNormal(new Vector3(-0.85f, 0.3f, 0.2f)));
            Assert.AreEqual(Vector3Int.back, GridMath.ToCardinalNormal(new Vector3(0.1f, -0.2f, -0.95f)));
        }

        [Test]
        public void SymmetryHelper_XAndY_ZeroAndHalfMirrorModes()
        {
            // World plane offsets
            Assert.AreEqual(0f, SymmetryHelper.GetMirrorPlaneWorldOffset(SymmetryMode.XZero, 2f), 0.001f);
            Assert.AreEqual(1f, SymmetryHelper.GetMirrorPlaneWorldOffset(SymmetryMode.XHalf, 2f), 0.001f);

            // X = 0 (single middle): x=0 -> x=0, x=2 -> x=-2
            Assert.AreEqual(new Vector3Int(0, 3, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(0, 3, 1), true, false, false, xHalf: false, yHalf: false));
            Assert.AreEqual(new Vector3Int(-2, 3, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(2, 3, 1), true, false, false, xHalf: false, yHalf: false));

            // X = 0.5 (double middle): x=0 -> x=1, x=-1 -> x=2
            Assert.AreEqual(new Vector3Int(1, 3, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(0, 3, 1), true, false, false, xHalf: true, yHalf: false));
            Assert.AreEqual(new Vector3Int(2, 3, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(-1, 3, 1), true, false, false, xHalf: true, yHalf: false));

            // Y = 0 (single middle): y=0 -> y=0, y=3 -> y=-3
            Assert.AreEqual(new Vector3Int(2, 0, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(2, 0, 1), false, true, false, xHalf: false, yHalf: false));
            Assert.AreEqual(new Vector3Int(2, -3, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(2, 3, 1), false, true, false, xHalf: false, yHalf: false));

            // Y = 0.5 (double middle): y=0 -> y=1, y=-1 -> y=2
            Assert.AreEqual(new Vector3Int(2, 1, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(2, 0, 1), false, true, false, xHalf: false, yHalf: true));
            Assert.AreEqual(new Vector3Int(2, 2, 1), SymmetryHelper.MirrorCellAxes(new Vector3Int(2, -1, 1), false, true, false, xHalf: false, yHalf: true));
        }

        [Test]
        public void SymmetryHelper_CombinedXYZ_ProducesUpTo7UniqueMirrors()
        {
            var cfg = new SymmetryConfig
            {
                XMode = SymmetryMode.XHalf,
                YMode = SymmetryMode.XHalf,
                MirrorZ = true
            };

            List<Vector3Int> mirrored = SymmetryHelper.GetAllMirroredCells(new Vector3Int(2, 3, 4), cfg);
            Assert.AreEqual(7, mirrored.Count);
            Assert.Contains(new Vector3Int(-1, 3, 4), mirrored);   // X flip (1 - 2 = -1)
            Assert.Contains(new Vector3Int(2, -2, 4), mirrored);   // Y flip (1 - 3 = -2)
            Assert.Contains(new Vector3Int(2, 3, -4), mirrored);   // Z flip
            Assert.Contains(new Vector3Int(-1, -2, -4), mirrored); // XYZ flip
        }

        [Test]
        public void SymmetryHelper_ComputeAllMirrors_ChiralSlopeFlipsIsMirroredOnOddReflections()
        {
            BlockDefinitionSO corner = MakeDef("tri_corner_test", Vector3Int.one, BlockCategory.Slope, SlopeShape.CornerPyramid);
            var cfg = new SymmetryConfig { XMode = SymmetryMode.XZero, YMode = SymmetryMode.XZero };

            List<MirroredPlacement> mirrors = SymmetryHelper.ComputeAllMirrors(corner, new Vector3Int(2, 3, 0), Int3.Zero, cfg, sourceMirrored: false);
            Assert.AreEqual(3, mirrors.Count);

            // Odd reflections (X only, Y only) must flip IsMirrored = true; even reflection (XY) must keep IsMirrored = false
            int flippedCount = 0;
            int unflippedCount = 0;
            foreach (MirroredPlacement m in mirrors)
            {
                if (m.IsMirrored) flippedCount++;
                else unflippedCount++;
            }
            Assert.AreEqual(2, flippedCount, "Single-axis reflections of chiral CornerPyramid must toggle IsMirrored.");
            Assert.AreEqual(1, unflippedCount, "Double-axis (XY) reflection of chiral CornerPyramid must preserve IsMirrored.");
        }
    }
}
