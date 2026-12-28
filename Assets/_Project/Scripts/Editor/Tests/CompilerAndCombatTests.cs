using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VoxelStarship.Combat;
using VoxelStarship.Compiler;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class CompilerAndCombatTests
    {
        private const string CatalogPath = "Assets/_Project/Data/Catalog/BlockCatalog.asset";
        private BlockCatalogSO _catalog;
        private GameObject _compilerHost;
        private ShipCompiler _compiler;
        private readonly List<GameObject> _spawnedObjects = new();
        private readonly List<Object> _createdAssets = new();

        [SetUp]
        public void SetUp()
        {
            _catalog = AssetDatabase.LoadAssetAtPath<BlockCatalogSO>(CatalogPath);
            Assert.IsNotNull(_catalog, "BlockCatalog.asset is required.");
            _catalog.InitializeLookup();

            _compilerHost = new GameObject("TestShipCompilerHost");
            _compiler = _compilerHost.AddComponent<ShipCompiler>();
            var so = new SerializedObject(_compiler);
            so.FindProperty("blockCatalog").objectReferenceValue = _catalog;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _spawnedObjects)
                if (go != null) Object.DestroyImmediate(go);
            _spawnedObjects.Clear();

            foreach (Object o in _createdAssets)
                if (o != null) Object.DestroyImmediate(o);
            _createdAssets.Clear();

            if (_compilerHost != null) Object.DestroyImmediate(_compilerHost);
        }

        private CompiledShip CompileTracked(ShipBlueprint bp, Vector3 pos, int teamId = 0)
        {
            CompiledShip compiled = _compiler.CompileShip(bp, pos, Quaternion.identity, teamId);
            Assert.IsNotNull(compiled, "ShipCompiler.CompileShip returned null.");
            _spawnedObjects.Add(compiled.gameObject);
            return compiled;
        }

        [Test]
        public void ShipCompiler_CompilesFullFueledShipWithStatsShieldTurretAndHitboxes()
        {
            var bp = new ShipBlueprint { ShipName = "Test_Frigate", GridScale = 1f };
            bp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 2), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, 1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("reactor_fusion_medium_2x2x2", new Vector3Int(0, 0, -1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("fuel_depot_1x1x1", new Vector3Int(-1, 0, -1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("shield_gen_1x1x1", new Vector3Int(0, 1, 1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("engine_ion_1x1x2", new Vector3Int(0, 0, -3), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("turret_laser_1x2x1", new Vector3Int(1, 2, -1), Vector3Int.zero, Color.gray));
            bp.PowerCables.Add(new PowerCableCellData(new Vector3Int(0, 0, 1), CableTier.Tier2_Superconductor));

            CompiledShip ship = CompileTracked(bp, Vector3.zero, teamId: 0);

            Assert.Greater(ship.BakedVertexCount, 0);
            Assert.Greater(ship.BakedTriangleCount, 0);
            Assert.Greater(ship.Stats.MaxHull, 500f);
            Assert.Greater(ship.Stats.MaxShield, 400f);
            Assert.Greater(ship.Stats.MaxFuel, 1000f);
            Assert.Greater(ship.Stats.PowerRegenPerSec, 100f, "Fueled 2x2x2 reactor must generate power.");
            Assert.IsTrue(ship.Stats.CanMove);
            Assert.AreEqual(1, ship.Turrets.Count);
            Assert.AreEqual(1, ship.Engines.Count);
            Assert.IsNotNull(ship.Shield);
            Assert.GreaterOrEqual(ship.CriticalHitboxes.Count, 1);
        }

        [Test]
        public void ShieldBubble_StrictlyEnclosesAllBlockCornersForExtremeShipShapes()
        {
            // Test 3 tricky silhouettes: wide boxy cube, tall L-shape, and asymmetric negative-Y keel
            var blueprints = new List<ShipBlueprint>();

            // 1. Boxy dreadnought hull (worst-case 8-corner test)
            var boxBp = new ShipBlueprint { ShipName = "Boxy_Cube", GridScale = 1f };
            boxBp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 0), Vector3Int.zero, Color.gray));
            boxBp.Blocks.Add(new PlacedBlockData("reactor_fusion_1x1x1", new Vector3Int(1, 0, 0), Vector3Int.zero, Color.gray));
            boxBp.Blocks.Add(new PlacedBlockData("fuel_depot_1x1x1", new Vector3Int(2, 0, 0), Vector3Int.zero, Color.gray));
            boxBp.Blocks.Add(new PlacedBlockData("shield_gen_1x1x1", new Vector3Int(1, 1, 0), Vector3Int.zero, Color.gray));
            boxBp.Blocks.Add(new PlacedBlockData("hull_cube_2x2x2", new Vector3Int(-4, -3, -4), Vector3Int.zero, Color.gray));
            boxBp.Blocks.Add(new PlacedBlockData("hull_cube_2x2x2", new Vector3Int(4, 3, 4), Vector3Int.zero, Color.gray));
            blueprints.Add(boxBp);

            // 2. Asymmetric tall L-shaped keel in negative Y
            var lBp = new ShipBlueprint { ShipName = "NegativeY_LShape", GridScale = 1f };
            lBp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, -10, 0), Vector3Int.zero, Color.gray));
            lBp.Blocks.Add(new PlacedBlockData("reactor_fusion_1x1x1", new Vector3Int(0, -11, 0), Vector3Int.zero, Color.gray));
            lBp.Blocks.Add(new PlacedBlockData("fuel_depot_1x1x1", new Vector3Int(0, -12, 0), Vector3Int.zero, Color.gray));
            lBp.Blocks.Add(new PlacedBlockData("shield_gen_1x1x1", new Vector3Int(1, -11, 0), Vector3Int.zero, Color.gray));
            lBp.Blocks.Add(new PlacedBlockData("hull_cube_2x2x2", new Vector3Int(6, -15, -6), Vector3Int.zero, Color.gray));
            lBp.Blocks.Add(new PlacedBlockData("hull_cube_2x2x2", new Vector3Int(-5, -8, 5), Vector3Int.zero, Color.gray));
            blueprints.Add(lBp);

            foreach (ShipBlueprint bp in blueprints)
            {
                CompiledShip ship = CompileTracked(bp, Vector3.zero);
                Assert.IsNotNull(ship.Shield, $"ShieldBubble missing on {bp.ShipName}");

                Transform sphere = ship.Shield.transform.Find("ShieldEllipsoidMesh");
                Assert.IsNotNull(sphere, "ShieldEllipsoidMesh child must exist.");

                Vector3 shieldCenter = sphere.localPosition;
                // PrimitiveType.Sphere radius is 0.5 -> semi-axes = localScale * 0.5
                Vector3 semi = sphere.localScale * 0.5f;

                foreach (PlacedBlockData bd in bp.Blocks)
                {
                    BlockDefinitionSO def = _catalog.GetBlockOrNull(bd.BlockId);
                    Vector3Int[] cells = GridMath.GetOccupiedCellsArray(bd.Position, def.Dimensions, bd.Rotation);
                    foreach (Vector3Int cell in cells)
                    {
                        Vector3 cellLocal = GridMath.GridToWorld(cell, bp.GridScale) - ship.CenterOfMassGridOffset;
                        float half = bp.GridScale * 0.5f;

                        // Check all 8 corners of this occupied cell
                        for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 corner = cellLocal + new Vector3(sx * half, sy * half, sz * half);
                            Vector3 d = corner - shieldCenter;
                            float ellipsoidEq = (d.x * d.x) / (semi.x * semi.x)
                                              + (d.y * d.y) / (semi.y * semi.y)
                                              + (d.z * d.z) / (semi.z * semi.z);

                            Assert.LessOrEqual(ellipsoidEq, 1.0f,
                                $"Block '{bd.BlockId}' cell {cell} corner poked OUTSIDE shield on '{bp.ShipName}' (ellipsoidEq={ellipsoidEq:0.000}).");
                        }
                    }
                }
            }
        }

        [Test]
        public void NegativeYBuiltShip_LivingAimCenterTargetsRealHullBlocks()
        {
            // Build an entire ship deep in negative Y coordinates (-12 .. -15)
            var bp = new ShipBlueprint { ShipName = "Subsurface_NegativeY_Ship", GridScale = 1f };
            bp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, -12, 0), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_2x2x2", new Vector3Int(0, -14, -1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_2x2x2", new Vector3Int(-2, -14, -1), Vector3Int.zero, Color.gray));

            Vector3 spawnPos = new Vector3(50f, 10f, 80f);
            CompiledShip ship = CompileTracked(bp, spawnPos, teamId: 1);

            Vector3 aimWorld = ship.VoxelDamageGrid.GetLivingAimCenterWorld();
            // Aim point must be within the actual ship collider bounds (close to spawnPos, never at world origin or empty void)
            Assert.Less(Vector3.Distance(aimWorld, spawnPos), 5f,
                "Living aim center for negative-Y built ship must resolve inside the compiled ship's hull.");
        }

        [Test]
        public void ReactorExplosion_DestroyingSmallAndLargeReactorsTriggersScaledBlasts()
        {
            // 1. Small 1x1x1 reactor detonation
            var bpSmall = new ShipBlueprint { ShipName = "SmallReactorBlast", GridScale = 1f };
            bpSmall.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 2), Vector3Int.zero, Color.gray));
            bpSmall.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, 1), Vector3Int.zero, Color.gray));
            bpSmall.Blocks.Add(new PlacedBlockData("reactor_fusion_1x1x1", new Vector3Int(0, 0, 0), Vector3Int.zero, Color.gray));
            bpSmall.Blocks.Add(new PlacedBlockData("fuel_depot_1x1x1", new Vector3Int(1, 0, 0), Vector3Int.zero, Color.gray));

            CompiledShip shipSmall = CompileTracked(bpSmall, Vector3.zero);
            float smallRadius = 0f;
            shipSmall.VoxelDamageGrid.OnVolatileBlastDetonated += (_, r) => { if (r > smallRadius) smallRadius = r; };

            RuntimeBlockState smallReactorBlock = FindBlockState(shipSmall.VoxelDamageGrid, "reactor_fusion_1x1x1");
            Assert.IsNotNull(smallReactorBlock);
            shipSmall.VoxelDamageGrid.ApplyLocalizedBlockDamage(smallReactorBlock, 99999f, shipSmall.Stats);
            Assert.GreaterOrEqual(smallRadius, 7.5f, "Exposed 1x1x1 reactor blast radius should be large (>= 7.5m).");

            // 2. Heavy 3x3x3 reactor detonation must be even larger
            var bpHeavy = new ShipBlueprint { ShipName = "HeavyReactorBlast", GridScale = 1f };
            bpHeavy.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 5), Vector3Int.zero, Color.gray));
            bpHeavy.Blocks.Add(new PlacedBlockData("reactor_fusion_heavy_3x3x3", new Vector3Int(0, 0, 0), Vector3Int.zero, Color.gray));
            bpHeavy.Blocks.Add(new PlacedBlockData("fuel_depot_1x1x1", new Vector3Int(-1, 0, 0), Vector3Int.zero, Color.gray));

            CompiledShip shipHeavy = CompileTracked(bpHeavy, new Vector3(100f, 0f, 0f));
            float heavyRadius = 0f;
            shipHeavy.VoxelDamageGrid.OnVolatileBlastDetonated += (_, r) => { if (r > heavyRadius) heavyRadius = r; };

            RuntimeBlockState heavyReactorBlock = FindBlockState(shipHeavy.VoxelDamageGrid, "reactor_fusion_heavy_3x3x3");
            Assert.IsNotNull(heavyReactorBlock);
            shipHeavy.VoxelDamageGrid.ApplyLocalizedBlockDamage(heavyReactorBlock, 99999f, shipHeavy.Stats);
            Assert.Greater(heavyRadius, smallRadius + 4f, "3x3x3 reactor must produce a substantially larger blast than 1x1x1.");
        }

        [Test]
        public void CombatDamageResolver_ShieldAbsorptionRicochetAndArmorPenetration()
        {
            var bp = new ShipBlueprint { ShipName = "Target_Cruiser", GridScale = 1f };
            bp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 0), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("slope_2x1x1", new Vector3Int(0, 0, 1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("reactor_fusion_1x1x1", new Vector3Int(0, 0, -1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("fuel_depot_1x1x1", new Vector3Int(1, 0, -1), Vector3Int.zero, Color.gray));
            bp.Blocks.Add(new PlacedBlockData("shield_gen_1x1x1", new Vector3Int(-1, 0, -1), Vector3Int.zero, Color.gray));

            CompiledShip compiled = CompileTracked(bp, Vector3.zero, teamId: 1);
            CombatUnit unit = compiled.gameObject.AddComponent<CombatUnit>();

            WeaponDefinitionSO cannon = ScriptableObject.CreateInstance<WeaponDefinitionSO>();
            cannon.BaseDamage = 100f;
            cannon.ShieldMultiplier = 1f;
            cannon.HullMultiplier = 1f;
            cannon.ArmorPenetration = 10f;
            cannon.SmallTargetMultiplier = 1f;
            cannon.LargeTargetMultiplier = 1f;
            cannon.CanRicochet = true;
            _createdAssets.Add(cannon);

            // 1. Hit while shield is active -> absorbed by shield
            float shieldBefore = compiled.Stats.CurrentShield;
            ImpactResolution shieldHit = CombatDamageResolver.ResolveShipHit(unit, 0, cannon, Vector3.forward, Vector3.forward, Vector3.back);
            Assert.IsTrue(shieldHit.HitShield);
            Assert.Less(compiled.Stats.CurrentShield, shieldBefore);
            Assert.AreEqual(0f, shieldHit.HullDamageDealt, 0.001f);

            // 2. Deplete shield, then fire at steep grazing angle (80° incidence) -> must ricochet!
            compiled.Stats.ApplyShieldDamage(99999f, 1f);
            Assert.IsFalse(compiled.Stats.HasActiveShield);

            Vector3 grazingDir = new Vector3(Mathf.Sin(80f * Mathf.Deg2Rad), 0f, -Mathf.Cos(80f * Mathf.Deg2Rad)).normalized;
            ImpactResolution ricochetHit = CombatDamageResolver.ResolveShipHit(unit, 0, cannon, Vector3.forward, Vector3.forward, grazingDir);
            Assert.IsTrue(ricochetHit.DidRicochet, "80-degree grazing shot on armor must ricochet.");

            // 3. Direct perpendicular hit -> deals hull damage without ricochet
            ImpactResolution directHit = CombatDamageResolver.ResolveShipHit(unit, 0, cannon, Vector3.forward, Vector3.forward, Vector3.back);
            Assert.IsFalse(directHit.DidRicochet);
            Assert.Greater(directHit.HullDamageDealt, 0f);
        }

        [Test]
        public void ShipCompiler_CargoHoldRequiresPoweredClearExteriorBay_AndDeductsOnDestruction()
        {
            // 1. Properly linked & powered Cargo Hold -> Conveyor -> Exterior Cargo Bay (+Z clear)
            var linkedBp = new ShipBlueprint { ShipName = "Freighter_Valid", GridScale = 1f };
            linkedBp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 0), Vector3Int.zero, Color.gray));
            linkedBp.Blocks.Add(new PlacedBlockData("reactor_fusion_1x1x1", new Vector3Int(0, 0, -1), Vector3Int.zero, Color.gray));
            linkedBp.Blocks.Add(new PlacedBlockData("fuel_depot_1x1x1", new Vector3Int(-1, 0, -1), Vector3Int.zero, Color.gray));
            linkedBp.Blocks.Add(new PlacedBlockData("cargo_bay_exterior_2x2x2", new Vector3Int(1, 0, 0), Vector3Int.zero, Color.gray));
            linkedBp.Blocks.Add(new PlacedBlockData("cargo_conveyor_1x1x1", new Vector3Int(1, 0, -1), Vector3Int.zero, Color.gray));
            linkedBp.Blocks.Add(new PlacedBlockData("cargo_hold_2x2x2", new Vector3Int(1, 0, -3), Vector3Int.zero, Color.gray));
            // Embedded power cable from reactor (0,0,-1) -> cockpit (0,0,0) -> cargo bay (1,0,0)
            linkedBp.PowerCables.Add(new PowerCableCellData(new Vector3Int(0, 0, -1), CableTier.Tier1_Copper));
            linkedBp.PowerCables.Add(new PowerCableCellData(new Vector3Int(0, 0, 0), CableTier.Tier1_Copper));
            linkedBp.PowerCables.Add(new PowerCableCellData(new Vector3Int(1, 0, 0), CableTier.Tier1_Copper));

            CompiledShip validShip = CompileTracked(linkedBp, Vector3.zero, teamId: 0);
            Assert.AreEqual(2400f, validShip.Stats.MaxCargo, 0.1f, "Linked & powered Cargo Hold must provide 2400 cargo.");
            Assert.AreEqual(1, validShip.Stats.ActiveCargoBayCount);
            Assert.AreEqual(0f, validShip.Stats.MaxAmmo, 0.1f, "Cargo Hold must NOT leak into weapon Ammo pool.");

            // Destroying the Cargo Hold deducts its capacity without volatile explosion
            RuntimeBlockState holdState = FindBlockState(validShip.VoxelDamageGrid, "cargo_hold_2x2x2");
            Assert.IsNotNull(holdState);
            Assert.IsFalse(holdState.IsVolatileBlock, "Cargo Hold must never be volatile.");
            validShip.VoxelDamageGrid.ApplyLocalizedBlockDamage(holdState, 99999f, validShip.Stats);
            Assert.AreEqual(0f, validShip.Stats.MaxCargo, 0.1f);

            // 2. Obstructed Exterior Cargo Bay (+Z blocked by armor cube at z=2) -> 0 usable cargo!
            var blockedBp = new ShipBlueprint { ShipName = "Freighter_Blocked", GridScale = 1f };
            foreach (PlacedBlockData b in linkedBp.Blocks) blockedBp.Blocks.Add(b);
            foreach (PowerCableCellData c in linkedBp.PowerCables) blockedBp.PowerCables.Add(c);
            blockedBp.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(1, 0, 2), Vector3Int.zero, Color.gray));

            CompiledShip blockedShip = CompileTracked(blockedBp, new Vector3(40f, 0f, 0f), teamId: 0);
            Assert.AreEqual(0f, blockedShip.Stats.MaxCargo, 0.1f, "Obstructed Exterior Cargo Bay must grant 0 usable cargo.");
            Assert.AreEqual(0, blockedShip.Stats.ActiveCargoBayCount);
        }

        [Test]
        public void MeshBaker_DirectFlatArrayBake_HandlesHundredsOfRotatedBlocksWithExactVertexRanges()
        {
            BlockDefinitionSO hull = _catalog.GetBlockOrNull("hull_cube_1x1x1");
            BlockDefinitionSO slope = _catalog.GetBlockOrNull("slope_2x1x1");
            Assert.IsNotNull(hull);
            Assert.IsNotNull(slope);

            var entries = new List<StaticBlockEntry>(400);
            for (int i = 0; i < 400; i++)
            {
                bool useSlope = (i % 5 == 0);
                entries.Add(new StaticBlockEntry
                {
                    BlockIndex = i,
                    Definition = useSlope ? slope : hull,
                    Data = new PlacedBlockData(
                        useSlope ? slope.BlockId : hull.BlockId,
                        new Vector3Int(i % 20, (i / 20) % 5, (i / 100) * 3),
                        new Vector3Int(0, (i % 4) * 90, 0),
                        (i % 2 == 0) ? Color.gray : Color.cyan)
                });
            }

            BakedHullResult baked = MeshBaker.BakeStaticHull(entries, 1f, Vector3.zero);
            Assert.IsNotNull(baked.CombinedMesh);
            _createdAssets.Add(baked.CombinedMesh);

            Assert.Greater(baked.VertexCount, 400 * 12);
            Assert.Greater(baked.TriangleCount, 400 * 6);
            Assert.AreEqual(400, baked.BlockVertexRanges.Count, "Every baked block must have an exact vertex range recorded.");
            Assert.AreEqual(baked.VertexCount, baked.CombinedMesh.normals.Length);
            Assert.AreEqual(baked.VertexCount, baked.CombinedMesh.colors32.Length);
            Assert.AreEqual(baked.VertexCount, baked.CombinedMesh.uv.Length);
        }

        private static RuntimeBlockState FindBlockState(ShipVoxelDamageGrid grid, string blockId)
        {
            var field = typeof(ShipVoxelDamageGrid).GetField("_allBlocks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var list = field?.GetValue(grid) as List<RuntimeBlockState>;
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i]?.Definition != null && list[i].Definition.BlockId == blockId)
                    return list[i];
            }
            return null;
        }
    }
}
