using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class PropulsionAndMeshTests
    {
        private readonly List<Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null) Object.DestroyImmediate(o);
            _created.Clear();
        }

        private BlockDefinitionSO MakeDef(string id, BlockCategory cat, Vector3Int dims, SlopeShape slope = SlopeShape.Wedge)
        {
            var d = ScriptableObject.CreateInstance<BlockDefinitionSO>();
            d.BlockId = id;
            d.DisplayName = id;
            d.Category = cat;
            d.Dimensions = dims;
            d.SlopeShape = slope;
            _created.Add(d);
            return d;
        }

        // =========================================================================
        // PROPULSION CALCULATOR
        // =========================================================================

        [Test]
        public void Propulsion_ZeroThrustIsImmobile_GyroStillAllowsTurning()
        {
            PropulsionProfile dead = PropulsionCalculator.Calculate(200f, 500f, new List<ThrusterSample>(), commandEfficiency: 1f, totalGyroTorque: 0f);
            Assert.IsFalse(dead.CanMove);
            Assert.IsFalse(dead.CanTurn);
            Assert.AreEqual(0f, dead.MaxSpeed);
            Assert.AreEqual(0f, dead.TurnRateDegPerSec);

            PropulsionProfile gyroOnly = PropulsionCalculator.Calculate(200f, 500f, new List<ThrusterSample>(), commandEfficiency: 1f, totalGyroTorque: 650f);
            Assert.IsFalse(gyroOnly.CanMove);
            Assert.IsTrue(gyroOnly.CanTurn, "Powered gyroscopes must allow pivoting in place even with zero thrusters.");
            Assert.Greater(gyroOnly.TurnRateDegPerSec, 5f);
        }

        [Test]
        public void Propulsion_DirectionalProjectionsBrakingAndCommandEfficiency()
        {
            var thrusters = new List<ThrusterSample>
            {
                new ThrusterSample { LocalPosRelativeToCom = new Vector3(0f, 0f, -5f), LocalThrustDir = Vector3.forward, EffectiveThrustKN = 400f, RampUpSeconds = 2f },
                new ThrusterSample { LocalPosRelativeToCom = new Vector3(4f, 0f, 0f), LocalThrustDir = Vector3.left, EffectiveThrustKN = 100f, RampUpSeconds = 1f }
            };

            PropulsionProfile full = PropulsionCalculator.Calculate(200f, 800f, thrusters, commandEfficiency: 1f);
            PropulsionProfile halfCmd = PropulsionCalculator.Calculate(200f, 800f, thrusters, commandEfficiency: 0.5f);

            Assert.IsTrue(full.CanMove);
            Assert.AreEqual(400f, full.ForwardThrust, 0.01f);
            Assert.AreEqual(100f, full.LeftThrust, 0.01f);
            Assert.Greater(full.BrakingDecel, 0f, "Automatic inertial dampeners must grant braking without reverse thrusters.");
            Assert.Greater(full.MaxSpeed, halfCmd.MaxSpeed);
            Assert.Greater(full.ForwardAccel, halfCmd.ForwardAccel);
            Assert.Greater(full.TurnRateDegPerSec, halfCmd.TurnRateDegPerSec);
            Assert.AreEqual(1.8f, full.EffectiveRampUpSeconds, 0.05f, "Weighted average of (400*2 + 100*1)/500 = 1.8s.");
        }

        // =========================================================================
        // PROCEDURAL MESHES (INCLUDING THRUSTER BOX WINDING & BAR REACTOR SPHERE)
        // =========================================================================

        [Test]
        public void ThrusterMesh_ForwardBoxHousingFacesAllPointOutward()
        {
            Vector3Int[] sizes =
            {
                new Vector3Int(1, 1, 2),
                new Vector3Int(2, 2, 4),
                new Vector3Int(3, 3, 9),
                new Vector3Int(5, 5, 12)
            };

            foreach (Vector3Int dim in sizes)
            {
                BlockDefinitionSO engine = MakeDef($"engine_test_{dim.x}x{dim.y}x{dim.z}", BlockCategory.Engine, dim);
                Mesh mesh = ProceduralBlockMesh.GetOrCreate(engine);
                Assert.IsNotNull(mesh);

                Vector3[] verts = mesh.vertices;
                int[] tris = mesh.triangles;
                // First 6 quads (12 triangles = 36 indices) are the forward drive housing box:
                // Face 0: +Z (Front), Face 1: -Z (Rear bulkhead), Face 2: -X (Left), Face 3: +X (Right), Face 4: +Y (Top), Face 5: -Y (Bottom)
                Vector3[] expectedNormals =
                {
                    Vector3.forward,
                    Vector3.back,
                    Vector3.left,
                    Vector3.right,
                    Vector3.up,
                    Vector3.down
                };

                Assert.GreaterOrEqual(tris.Length, 36);
                for (int face = 0; face < 6; face++)
                {
                    int ti = face * 6;
                    Vector3 a = verts[tris[ti]];
                    Vector3 b = verts[tris[ti + 1]];
                    Vector3 c = verts[tris[ti + 2]];
                    Vector3 faceNormal = Vector3.Cross(b - a, c - a).normalized;

                    float dot = Vector3.Dot(faceNormal, expectedNormals[face]);
                    Assert.Greater(dot, 0.95f,
                        $"Thruster {dim} box face {face} (expected {expectedNormals[face]}) is INSIDE-OUT! Got normal {faceNormal}.");
                }
            }
        }

        [Test]
        public void LargeReactorMesh_BuildsPlatformAndSphereWithinGridBounds()
        {
            BlockDefinitionSO smallR = MakeDef("r1", BlockCategory.Reactor, Vector3Int.one);
            Assert.IsFalse(ProceduralBlockMesh.IsLargeSphereReactor(smallR));

            Vector3Int[] largeDims =
            {
                new Vector3Int(2, 2, 2),
                new Vector3Int(3, 3, 3),
                new Vector3Int(5, 5, 5)
            };

            foreach (Vector3Int dim in largeDims)
            {
                BlockDefinitionSO r = MakeDef($"r_{dim.x}", BlockCategory.Reactor, dim);
                Assert.IsTrue(ProceduralBlockMesh.IsLargeSphereReactor(r));

                Mesh mesh = ProceduralBlockMesh.GetOrCreate(r);
                Assert.IsNotNull(mesh);
                Assert.Greater(mesh.vertexCount, 200, $"Large BAR-style reactor {dim} should have platform + pylons + sphere geometry.");
                Assert.Greater(mesh.triangles.Length, 600);

                // Bounds must stay neatly inside [-0.55, dim - 0.45] (no excessive clipping into neighbors)
                Bounds b = mesh.bounds;
                Assert.GreaterOrEqual(b.min.x, -0.58f);
                Assert.GreaterOrEqual(b.min.y, -0.58f);
                Assert.GreaterOrEqual(b.min.z, -0.58f);
                Assert.LessOrEqual(b.max.x, dim.x - 0.42f);
                Assert.LessOrEqual(b.max.y, dim.y - 0.42f);
                Assert.LessOrEqual(b.max.z, dim.z - 0.42f);

                // Verify glow visual builder works cleanly
                var host = new GameObject("GlowTestHost");
                _created.Add(host);
                GameObject glow = ProceduralBlockMesh.BuildReactorGlowVisual(host.transform, dim);
                Assert.IsNotNull(glow);
                Assert.IsNotNull(glow.GetComponent<MeshFilter>().sharedMesh);
            }
        }

        [Test]
        public void ArmorBoxesAndSlopes_GenerateValidGeometryAndUVMode()
        {
            BlockDefinitionSO armor222 = MakeDef("hull_cube_2x2x2", BlockCategory.Hull, new Vector3Int(2, 2, 2));
            Assert.IsFalse(ProceduralBlockMesh.UsesDirectionalAtlas(armor222), "Armor cubes must use full-tile structural plating UVs.");
            Mesh boxMesh = ProceduralBlockMesh.GetOrCreate(armor222);
            Assert.AreEqual(24, boxMesh.vertexCount);
            Assert.AreEqual(36, boxMesh.triangles.Length);

            foreach (SlopeShape shape in new[] { SlopeShape.Wedge, SlopeShape.ArrowheadTriangle, SlopeShape.CornerPyramid, SlopeShape.InvertedCornerPyramid })
            {
                BlockDefinitionSO slope = MakeDef($"slope_{shape}", BlockCategory.Slope, new Vector3Int(2, 1, 2), shape);
                Mesh normalMesh = ProceduralBlockMesh.GetOrCreate(slope, mirrored: false);
                Mesh mirroredMesh = ProceduralBlockMesh.GetOrCreate(slope, mirrored: true);

                Assert.Greater(normalMesh.vertexCount, 6);
                Assert.AreEqual(normalMesh.vertexCount, mirroredMesh.vertexCount);
                Assert.AreEqual(normalMesh.triangles.Length, mirroredMesh.triangles.Length);
            }
        }

        [Test]
        public void ExteriorCargoBay_GeneratesRecessedHangarMeshAndForcefieldWithinBounds()
        {
            foreach (Vector3Int dim in new[] { new Vector3Int(2, 2, 2), new Vector3Int(3, 2, 3) })
            {
                BlockDefinitionSO bay = MakeDef($"cargo_bay_{dim.x}x{dim.y}x{dim.z}", BlockCategory.Utility, dim);
                bay.IsCargoBay = true;
                bay.RequiresClearFront = true;

                Assert.IsTrue(ProceduralBlockMesh.IsExteriorCargoBay(bay));
                Mesh mesh = ProceduralBlockMesh.GetOrCreate(bay);
                Assert.IsNotNull(mesh);
                Assert.Greater(mesh.vertexCount, 24, "Recessed hangar bay mesh must have perimeter frame + alcove geometry.");

                Bounds b = mesh.bounds;
                Assert.GreaterOrEqual(b.min.x, -0.52f);
                Assert.LessOrEqual(b.max.x, dim.x - 0.48f);
                Assert.GreaterOrEqual(b.min.y, -0.52f);
                Assert.LessOrEqual(b.max.y, dim.y - 0.48f);
                Assert.GreaterOrEqual(b.min.z, -0.52f);
                Assert.LessOrEqual(b.max.z, dim.z - 0.48f);

                var host = new GameObject($"BayFieldHost_{dim.x}");
                _created.Add(host);
                GameObject field = ProceduralBlockMesh.BuildCargoBayForcefieldVisual(host.transform, dim);
                Assert.IsNotNull(field);
                Assert.IsNotNull(field.GetComponent<MeshFilter>().sharedMesh);
            }
        }
    }
}
