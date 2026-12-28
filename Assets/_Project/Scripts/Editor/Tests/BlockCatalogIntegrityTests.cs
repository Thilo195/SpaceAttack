using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class BlockCatalogIntegrityTests
    {
        private const string CatalogPath = "Assets/_Project/Data/Catalog/BlockCatalog.asset";
        private BlockCatalogSO _catalog;

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            _catalog = AssetDatabase.LoadAssetAtPath<BlockCatalogSO>(CatalogPath);
            Assert.IsNotNull(_catalog, $"BlockCatalog.asset must exist at '{CatalogPath}'.");
            _catalog.InitializeLookup();
        }

        [Test]
        public void Catalog_HasNoNullOrDuplicateBlockIds()
        {
            Assert.Greater(_catalog.AllBlocks.Count, 20, "Catalog should contain the full block roster.");

            var seenIds = new HashSet<string>();
            for (int i = 0; i < _catalog.AllBlocks.Count; i++)
            {
                BlockDefinitionSO def = _catalog.AllBlocks[i];
                Assert.IsNotNull(def, $"Catalog entry at index {i} is null.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.BlockId), $"Block '{def.name}' has an empty BlockId.");
                Assert.IsTrue(seenIds.Add(def.BlockId), $"Duplicate BlockId '{def.BlockId}' found in BlockCatalog.");
            }
        }

        [Test]
        public void AllBlocks_HaveValidStatsDimensionsAndMaterials()
        {
            foreach (BlockDefinitionSO def in _catalog.AllBlocks)
            {
                Assert.GreaterOrEqual(def.Dimensions.x, 1, $"{def.BlockId} Dimensions.x must be >= 1");
                Assert.GreaterOrEqual(def.Dimensions.y, 1, $"{def.BlockId} Dimensions.y must be >= 1");
                Assert.GreaterOrEqual(def.Dimensions.z, 1, $"{def.BlockId} Dimensions.z must be >= 1");
                Assert.Greater(def.Mass, 0f, $"{def.BlockId} Mass must be > 0");
                Assert.Greater(def.MaxHealth, 0f, $"{def.BlockId} MaxHealth must be > 0");
                Assert.IsNotNull(def.Material, $"{def.BlockId} must have a Material assigned.");

                if (def.Category == BlockCategory.Weapon)
                {
                    Assert.IsNotNull(def.WeaponDefinition, $"Weapon block '{def.BlockId}' must reference a WeaponDefinitionSO.");
                    Assert.Greater(def.WeaponDefinition.Range, 0f, $"{def.BlockId} weapon range must be > 0");
                    Assert.Greater(def.WeaponDefinition.BaseDamage, 0f, $"{def.BlockId} weapon damage must be > 0");
                    Assert.Greater(def.WeaponDefinition.FireCooldownSeconds, 0f, $"{def.BlockId} cooldown must be > 0");
                }
            }
        }

        [Test]
        public void MultiSizeArmorBlocks_ExistAndScaleProportionally()
        {
            BlockDefinitionSO a1 = RequireBlock("hull_cube_1x1x1");
            BlockDefinitionSO a2 = RequireBlock("hull_cube_2x1x1");
            BlockDefinitionSO a4 = RequireBlock("hull_cube_2x2x1");
            BlockDefinitionSO a8 = RequireBlock("hull_cube_2x2x2");

            Assert.AreEqual(new Vector3Int(1, 1, 1), a1.Dimensions);
            Assert.AreEqual(new Vector3Int(2, 1, 1), a2.Dimensions);
            Assert.AreEqual(new Vector3Int(2, 2, 1), a4.Dimensions);
            Assert.AreEqual(new Vector3Int(2, 2, 2), a8.Dimensions);

            Assert.AreEqual(a1.Mass * 2f, a2.Mass, 0.01f);
            Assert.AreEqual(a1.Mass * 4f, a4.Mass, 0.01f);
            Assert.AreEqual(a1.Mass * 8f, a8.Mass, 0.01f);

            Assert.AreEqual(a1.MaxHealth * 2f, a2.MaxHealth, 0.01f);
            Assert.AreEqual(a1.MaxHealth * 4f, a4.MaxHealth, 0.01f);
            Assert.AreEqual(a1.MaxHealth * 8f, a8.MaxHealth, 0.01f);
        }

        [Test]
        public void LargeReactors_HaveStrictlyBetterSpaceWeightAndCostEfficiency()
        {
            BlockDefinitionSO r1 = RequireBlock("reactor_fusion_1x1x1");
            BlockDefinitionSO r2 = RequireBlock("reactor_fusion_medium_2x2x2");
            BlockDefinitionSO r3 = RequireBlock("reactor_fusion_heavy_3x3x3");
            BlockDefinitionSO r5 = RequireBlock("reactor_fusion_capital_5x5x5");

            BlockDefinitionSO[] tiers = { r1, r2, r3, r5 };
            for (int i = 0; i < tiers.Length; i++)
            {
                Assert.AreEqual(BlockCategory.Reactor, tiers[i].Category, tiers[i].BlockId);
                Assert.IsTrue(tiers[i].IsVolatile, $"{tiers[i].BlockId} must be volatile.");
            }

            float MwPerVoxel(BlockDefinitionSO d) => d.PowerGeneration / (d.Dimensions.x * d.Dimensions.y * d.Dimensions.z);
            float MwPerTon(BlockDefinitionSO d) => d.PowerGeneration / d.Mass;
            float MwPerResource(BlockDefinitionSO d) => d.PowerGeneration / Mathf.Max(1, d.Cost.Steel + d.Cost.Copper + d.Cost.Titanium + d.Cost.Uranium);

            for (int i = 0; i < tiers.Length - 1; i++)
            {
                Assert.Greater(MwPerVoxel(tiers[i + 1]), MwPerVoxel(tiers[i]), $"{tiers[i + 1].BlockId} should have higher MW/voxel than {tiers[i].BlockId}");
                Assert.Greater(MwPerTon(tiers[i + 1]), MwPerTon(tiers[i]), $"{tiers[i + 1].BlockId} should have higher MW/ton than {tiers[i].BlockId}");
                Assert.Greater(MwPerResource(tiers[i + 1]), MwPerResource(tiers[i]), $"{tiers[i + 1].BlockId} should have higher MW/cost than {tiers[i].BlockId}");
            }
        }

        [Test]
        public void FuelLogisticsBlocks_ExistWithCorrectKindsAndVolatility()
        {
            BlockDefinitionSO tankSmall = RequireBlock("fuel_depot_1x1x1");
            BlockDefinitionSO tankLarge = RequireBlock("fuel_depot_large_2x2x2");
            BlockDefinitionSO pipe = RequireBlock("fuel_pipe_1x1x1");

            Assert.AreEqual(AmmoKind.Fuel, WeaponLogisticsSolver.ResolveDepotOrConveyorKind(tankSmall));
            Assert.AreEqual(AmmoKind.Fuel, WeaponLogisticsSolver.ResolveDepotOrConveyorKind(tankLarge));
            Assert.AreEqual(AmmoKind.Fuel, WeaponLogisticsSolver.ResolveDepotOrConveyorKind(pipe));

            Assert.IsTrue(tankSmall.IsVolatile);
            Assert.IsTrue(tankLarge.IsVolatile);
            Assert.Greater(tankSmall.AmmoCapacity, 0f);
            Assert.Greater(tankLarge.AmmoCapacity, tankSmall.AmmoCapacity * 8f, "2x2x2 Fuel Silo should have better density than 8x 1x1x1 tanks.");

            Assert.IsTrue(pipe.IsAmmoConveyor);
            Assert.IsFalse(pipe.IsVolatile, "Fuel pipe should be non-explosive like ammo conveyors.");
        }

        [Test]
        public void ScaledUpShieldsThrustersAndWhaleWeapons_ExistWithValidProgression()
        {
            BlockDefinitionSO s1 = RequireBlock("shield_gen_1x1x1");
            BlockDefinitionSO s2 = RequireBlock("shield_dreadnought_2x2x2");
            BlockDefinitionSO s3 = RequireBlock("shield_titan_3x3x3");
            BlockDefinitionSO s4 = RequireBlock("shield_citadel_4x4x4");

            Assert.Greater(s3.ShieldCapacity / 27f, s2.ShieldCapacity / 8f);
            Assert.Greater(s4.ShieldCapacity / 64f, s3.ShieldCapacity / 27f);
            Assert.Greater(s2.ShieldCapacity, s1.ShieldCapacity);

            BlockDefinitionSO eCap = RequireBlock("engine_capital_3x3x9");
            BlockDefinitionSO eLev = RequireBlock("engine_leviathan_5x5x12");
            Assert.Greater(eLev.ThrustForce / eLev.Mass, eCap.ThrustForce / eCap.Mass, "Leviathan drive should have superior thrust-to-weight.");
            Assert.IsTrue(eLev.RequiresClearBack);

            BlockDefinitionSO heavyLaser = RequireBlock("turret_heavy_laser_2x3x2");
            BlockDefinitionSO heavyMissile = RequireBlock("turret_heavy_missile_2x2x2");
            BlockDefinitionSO railgun = RequireBlock("turret_dreadnought_railgun_5x4x5");
            BlockDefinitionSO novaLance = RequireBlock("laser_spinal_nova_3x3x8");

            Assert.AreEqual(AmmoKind.None, WeaponLogisticsSolver.ResolveWeaponAmmoKind(heavyLaser));
            Assert.AreEqual(AmmoKind.Rockets, WeaponLogisticsSolver.ResolveWeaponAmmoKind(heavyMissile));
            Assert.AreEqual(AmmoKind.Shells, WeaponLogisticsSolver.ResolveWeaponAmmoKind(railgun));
            Assert.AreEqual(AmmoKind.None, WeaponLogisticsSolver.ResolveWeaponAmmoKind(novaLance));

            int railgunTotalCost = railgun.Cost.Steel + railgun.Cost.Copper + railgun.Cost.Titanium + railgun.Cost.Uranium;
            int novaTotalCost = novaLance.Cost.Steel + novaLance.Cost.Copper + novaLance.Cost.Titanium + novaLance.Cost.Uranium;
            Assert.Greater(railgunTotalCost, 5000, "Whale-tier Orbital Siege Railgun must carry massive resource cost.");
            Assert.Greater(novaTotalCost, 5000, "Whale-tier Spinal Nova Lance must carry massive resource cost.");
        }

        [Test]
        public void HubsAndUpgrades_NeverMasqueradeAsGeneratorsAndHaveFlatCaps()
        {
            foreach (BlockDefinitionSO def in _catalog.AllBlocks)
            {
                bool isHubOrUpgrade = def.IsMultistructureHub || def.UpgradeTarget != BlockUpgradeTarget.None;
                if (!isHubOrUpgrade) continue;

                Assert.AreNotEqual(BlockCategory.Shield, def.Category,
                    $"Hub/Upgrade '{def.BlockId}' must NOT have Category=Shield (causes solver to treat it as a shield generator!).");
                Assert.AreNotEqual(BlockCategory.Reactor, def.Category,
                    $"Hub/Upgrade '{def.BlockId}' must NOT have Category=Reactor.");
                Assert.AreEqual(0f, def.ShieldCapacity, 0.001f, $"Hub/Upgrade '{def.BlockId}' must have 0 ShieldCapacity.");
                Assert.AreEqual(0f, def.PowerGeneration, 0.001f, $"Hub/Upgrade '{def.BlockId}' must have 0 PowerGeneration.");
            }

            // Verify all Reactor upgrade modules exist and carry explicit flat caps
            Assert.IsTrue(RequireBlock("reactor_hub_1x1x1").IsMultistructureHub);
            Assert.Greater(WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(RequireBlock("upgrade_reactor_output_1x1x1")), 0f);
            Assert.Greater(WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(RequireBlock("upgrade_reactor_cooling_1x1x1")), 0f);
            Assert.Greater(WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(RequireBlock("upgrade_reactor_containment_1x1x1")), 0f);
            Assert.Greater(WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(RequireBlock("upgrade_shield_capacity_1x1x1")), 0f);
            Assert.Greater(WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(RequireBlock("upgrade_thruster_boost_1x1x1")), 0f);
            Assert.Greater(WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(RequireBlock("upgrade_energy_damage_1x1x1")), 0f);
        }

        [Test]
        public void StarDestroyerShallowSlopesAndCorners_ExistWithMatchingGeometry()
        {
            string[] requiredIds =
            {
                "slope_5x1x1", "slope_5x1x2", "slope_6x1x1", "slope_7x1x1",
                "slope_9x1x1", "slope_9x1x2", "slope_12x1x1", "slope_14x1x1", "slope_16x1x1",
                "tri_corner_4x1x9", "tri_corner_5x1x9", "tri_corner_6x1x12", "tri_corner_7x1x14", "tri_corner_7x1x16",
                "tri_inv_corner_4x1x9", "tri_inv_corner_5x1x9", "tri_inv_corner_6x1x12", "tri_inv_corner_7x1x14", "tri_inv_corner_7x1x16",
                "tri_arrow_4x1x9", "tri_arrow_5x1x9", "tri_arrow_6x1x12"
            };

            foreach (string id in requiredIds)
            {
                BlockDefinitionSO def = RequireBlock(id);
                Assert.AreEqual(BlockCategory.Slope, def.Category, id);
                Mesh mesh = VoxelStarship.EditorMode.ProceduralBlockMesh.GetOrCreate(def);
                Assert.IsNotNull(mesh, id);
                Assert.Greater(mesh.vertexCount, 6, id);
            }
        }

        [Test]
        public void CargoBlocks_ExistWithNo1x1FillerCrates_IncreasingDensityAndNonVolatile()
        {
            BlockDefinitionSO holdSmall = RequireBlock("cargo_hold_2x2x2");
            BlockDefinitionSO holdLarge = RequireBlock("cargo_hold_large_3x2x4");
            BlockDefinitionSO holdCap = RequireBlock("cargo_hold_capital_4x3x6");
            BlockDefinitionSO conveyor = RequireBlock("cargo_conveyor_1x1x1");
            BlockDefinitionSO baySmall = RequireBlock("cargo_bay_exterior_2x2x2");
            BlockDefinitionSO bayCap = RequireBlock("cargo_bay_capital_3x2x3");

            // No 1x1x1 cargo holds anywhere in the catalog
            foreach (BlockDefinitionSO def in _catalog.AllBlocks)
            {
                if (def != null && def.AmmoCapacity > 0f && WeaponLogisticsSolver.ResolveDepotOrConveyorKind(def) == AmmoKind.Cargo)
                {
                    int vol = def.Dimensions.x * def.Dimensions.y * def.Dimensions.z;
                    Assert.GreaterOrEqual(vol, 8, $"Cargo Hold '{def.BlockId}' must be at least 2x2x2 (no 1x1x1 filler crates).");
                    Assert.IsFalse(def.IsVolatile, $"Cargo Hold '{def.BlockId}' must not be volatile.");
                }
            }

            float dSmall = holdSmall.AmmoCapacity / (holdSmall.Dimensions.x * holdSmall.Dimensions.y * holdSmall.Dimensions.z);
            float dLarge = holdLarge.AmmoCapacity / (holdLarge.Dimensions.x * holdLarge.Dimensions.y * holdLarge.Dimensions.z);
            float dCap = holdCap.AmmoCapacity / (holdCap.Dimensions.x * holdCap.Dimensions.y * holdCap.Dimensions.z);
            Assert.Greater(dLarge, dSmall, "Large Cargo Hold must have higher cargo/voxel density than 2x2x2 Hold.");
            Assert.Greater(dCap, dLarge, "Capital Cargo Vault must have higher cargo/voxel density than Large Hold.");

            Assert.IsTrue(conveyor.IsAmmoConveyor);
            Assert.AreEqual(AmmoKind.Cargo, WeaponLogisticsSolver.ResolveDepotOrConveyorKind(conveyor));
            Assert.IsFalse(conveyor.IsVolatile);

            Assert.IsTrue(baySmall.IsCargoBay);
            Assert.IsTrue(baySmall.RequiresClearFront);
            Assert.Greater(baySmall.PowerConsumption, 0f);
            Assert.Greater(baySmall.CommandPointCost, 0);

            Assert.IsTrue(bayCap.IsCargoBay);
            Assert.IsTrue(bayCap.RequiresClearFront);
            Assert.Greater(bayCap.PowerConsumption, baySmall.PowerConsumption);
            Assert.Greater(bayCap.CommandPointCost, baySmall.CommandPointCost);
        }

        [Test]
        public void MegaRoundThrustersReactorsAndNonBoxLargeUpgrades_ExistWithMissingCornerFootprints()
        {
            // 9x9 and 11x11 round mega thrusters
            BlockDefinitionSO eng9 = RequireBlock("engine_super_dreadnought_9x9x18");
            BlockDefinitionSO eng11 = RequireBlock("engine_executor_11x11x22");
            Assert.AreEqual(BlockFootprintShape.RoundedCylinderZ, eng9.FootprintShape);
            Assert.AreEqual(BlockFootprintShape.RoundedCylinderZ, eng11.FootprintShape);
            Assert.Less(
                VoxelStarship.EditorMode.GridMath.GetOccupiedCellsArray(Vector3Int.zero, eng9, Int3.Zero).Length,
                9 * 9 * 18,
                "9x9x18 mega thruster must omit corner voxels.");
            Assert.Greater(eng11.ThrustForce, eng9.ThrustForce);

            // 9x9x9 and 11x11x11 round mega reactors
            BlockDefinitionSO r9 = RequireBlock("reactor_fusion_super_9x9x9");
            BlockDefinitionSO r11 = RequireBlock("reactor_fusion_omega_11x11x11");
            Assert.AreEqual(BlockFootprintShape.RoundedOctagon, r9.FootprintShape);
            Assert.AreEqual(BlockFootprintShape.RoundedOctagon, r11.FootprintShape);
            int r9Cells = VoxelStarship.EditorMode.GridMath.GetOccupiedCellsArray(Vector3Int.zero, r9, Int3.Zero).Length;
            int r11Cells = VoxelStarship.EditorMode.GridMath.GetOccupiedCellsArray(Vector3Int.zero, r11, Int3.Zero).Length;
            Assert.Less(r9Cells, 9 * 9 * 9, "9x9x9 round reactor must omit corner cells.");
            Assert.Less(r11Cells, 11 * 11 * 11, "11x11x11 round reactor must omit corner cells.");
            Assert.Greater(r11.PowerGeneration, r9.PowerGeneration);

            // All 15 large non-box upgrades exist, are NOT simple boxes, and have valid UpgradeTarget
            string[] largeUpgradeIds =
            {
                "upgrade_energy_damage_star_3x3x3",
                "upgrade_energy_range_cross_3x3x3",
                "upgrade_energy_firerate_hframe_3x2x3",
                "upgrade_energy_pen_tshape_3x2x3",
                "upgrade_reactor_output_star_3x3x3",
                "upgrade_reactor_cooling_hframe_3x2x3",
                "upgrade_reactor_containment_cross_3x3x3",
                "upgrade_shield_capacity_star_3x3x3",
                "upgrade_shield_regen_hframe_3x2x3",
                "upgrade_shield_resist_tshape_3x2x3",
                "upgrade_shield_reboot_cross_3x3x3",
                "upgrade_thruster_boost_star_3x3x3",
                "upgrade_thruster_ramp_cross_3x3x3",
                "upgrade_thruster_efficiency_hframe_3x2x3",
                "upgrade_thruster_vector_tshape_3x2x3"
            };

            foreach (string id in largeUpgradeIds)
            {
                BlockDefinitionSO def = RequireBlock(id);
                Assert.AreEqual(BlockCategory.Utility, def.Category, id);
                Assert.AreNotEqual(BlockFootprintShape.Box, def.FootprintShape, $"{id} must use a non-box footprint.");
                Assert.AreNotEqual(BlockUpgradeTarget.None, def.UpgradeTarget, id);

                Vector3Int[] occupied = VoxelStarship.EditorMode.GridMath.GetOccupiedCellsArray(Vector3Int.zero, def, Int3.Zero);
                int boxVol = def.Dimensions.x * def.Dimensions.y * def.Dimensions.z;
                Assert.Less(occupied.Length, boxVol, $"{id} must occupy fewer cells than its bounding box.");
                Assert.Greater(occupied.Length, 0, id);

                Mesh mesh = VoxelStarship.EditorMode.ProceduralBlockMesh.GetOrCreate(def);
                Assert.IsNotNull(mesh, id);
                Assert.Greater(mesh.vertexCount, 24, id);
            }
        }

        private BlockDefinitionSO RequireBlock(string blockId)
        {
            BlockDefinitionSO def = _catalog.GetBlockOrNull(blockId);
            Assert.IsNotNull(def, $"Required block '{blockId}' was not found in BlockCatalog.");
            return def;
        }
    }
}
