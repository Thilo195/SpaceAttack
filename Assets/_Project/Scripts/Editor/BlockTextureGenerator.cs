using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;

namespace VoxelStarship.EditorTools
{
    /// <summary>
    /// Procedurally generates crisp 512x512 sci-fi PBR texture sets (Albedo, Normal, Metallic/Smoothness, Emission)
    /// and URP Particles/Lit materials (compatible with both Editor MaterialPropertyBlock tinting and Combat
    /// MeshBaker vertex colors), then assigns them to every BlockDefinitionSO asset.
    /// </summary>
    [InitializeOnLoad]
    public static class BlockTextureGenerator
    {
        private const int TexSize = 512;
        private const string TexturesFolder = "Assets/_Project/Art/Textures";
        private const string MaterialsFolder = "Assets/_Project/Art/Materials";
        private const string BlocksFolder = "Assets/_Project/Data/Blocks/Blocks";
        private const string WeaponsFolder = "Assets/_Project/Data/Weapons";
        private const string CatalogPath = "Assets/_Project/Data/Catalog/BlockCatalog.asset";

        private enum VisualProfile
        {
            Hull,
            Slope,
            Cockpit,
            CommandBridge,
            Engine,
            Reactor,
            Shield,
            AmmoDepot,
            AmmoConveyor,
            RocketDepot,
            RocketConveyor,
            EnergyHub,
            EnergyUpgradeRange,
            EnergyUpgradeFireRate,
            EnergyUpgradeDamage,
            EnergyUpgradePen,
            PowerConduit,
            TurretArtillery,
            TurretIon,
            TurretFlak,
            TurretMissile,
            TurretLaser,
            FixedLaserArray,
            Gyroscope,
            ShieldHub,
            ShieldUpgradeCap,
            ShieldUpgradeRegen,
            ShieldUpgradeResist,
            ShieldUpgradeReboot,
            ThrusterHub,
            ThrusterUpgradeBoost,
            ThrusterUpgradeRamp,
            ThrusterUpgradeEfficiency,
            ThrusterUpgradeVector
        }

        static BlockTextureGenerator()
        {
            EditorApplication.delayCall += AutoGenerateIfMissing;
        }

        private static void AutoGenerateIfMissing()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode)
                return;

            bool provisionedNewBlocks = EnsureCoreBlocksAndStatsConfigured();

            string[] blockGuids = AssetDatabase.FindAssets("t:BlockDefinitionSO", new[] { "Assets/_Project/Data" });
            if (blockGuids.Length == 0) return;

            bool anyMissing = provisionedNewBlocks;
            if (!anyMissing)
            {
                foreach (string guid in blockGuids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var def = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(path);
                    if (def != null && def.Material == null)
                    {
                        anyMissing = true;
                        break;
                    }
                }
            }

            if (anyMissing)
            {
                GenerateAndAssignAll(forceRegenerate: false);
            }
        }

        [MenuItem("Tools/Voxel Starship/Generate & Assign Block Textures")]
        public static void MenuGenerateAndAssignAll()
        {
            EnsureCoreBlocksAndStatsConfigured();
            GenerateAndAssignAll(forceRegenerate: true);
        }

        /// <summary>
        /// Ensures the 1x1x1 Heavy Power Conduit and 2x1x2 Command Bridge blocks exist in the catalog,
        /// and initializes Command Point / Power Network defaults on existing block assets if unset.
        /// </summary>
        private static bool EnsureCoreBlocksAndStatsConfigured()
        {
            EnsureFolder(BlocksFolder);
            bool changed = false;

            // 1. Create 1x1x1 Heavy Power Conduit block (600 MW trunk bus for capital ships)
            string conduitPath = $"{BlocksFolder}/power_conduit_1x1x1.asset";
            var conduitDef = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(conduitPath);
            if (conduitDef == null)
            {
                conduitDef = ScriptableObject.CreateInstance<BlockDefinitionSO>();
                conduitDef.BlockId = "power_conduit_1x1x1";
                conduitDef.DisplayName = "power_conduit_1x1x1";
                conduitDef.Category = BlockCategory.PowerConduit;
                conduitDef.Dimensions = Vector3Int.one;
                conduitDef.BakeIntoStaticHull = true;
                conduitDef.Mass = 18f;
                conduitDef.MaxHealth = 180f;
                conduitDef.ArmorValue = 10f;
                conduitDef.BuiltInPowerTransferCapacity = 2500f;
                conduitDef.SupportsEmbeddedCable = true;
                conduitDef.Cost = new ResourceCost { Steel = 28, Copper = 65, Titanium = 36, Uranium = 12 };
                conduitDef.BuildTimeSeconds = 4f;
                AssetDatabase.CreateAsset(conduitDef, conduitPath);
                changed = true;
            }

            // 2. Create 2x1x2 Armored Command Bridge block (high CP generation for frigates/cruisers/dreadnoughts)
            string bridgePath = $"{BlocksFolder}/command_bridge_2x1x2.asset";
            var bridgeDef = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(bridgePath);
            if (bridgeDef == null)
            {
                bridgeDef = ScriptableObject.CreateInstance<BlockDefinitionSO>();
                bridgeDef.BlockId = "command_bridge_2x1x2";
                bridgeDef.DisplayName = "command_bridge_2x1x2";
                bridgeDef.Category = BlockCategory.Cockpit;
                bridgeDef.Dimensions = new Vector3Int(2, 1, 2);
                bridgeDef.BakeIntoStaticHull = true;
                bridgeDef.Mass = 55f;
                bridgeDef.MaxHealth = 340f;
                bridgeDef.ArmorValue = 16f;
                bridgeDef.PowerGeneration = 30f;
                bridgeDef.CommandPointGeneration = 56;
                bridgeDef.SupportsEmbeddedCable = true;
                bridgeDef.Cost = new ResourceCost { Steel = 25, Copper = 18, Titanium = 12 };
                bridgeDef.BuildTimeSeconds = 4f;
                AssetDatabase.CreateAsset(bridgeDef, bridgePath);
                changed = true;
            }

            // 2B. Create 3x3x3 Capital Siege Cannon weapon + block
            EnsureFolder(WeaponsFolder);
            string capitalWeaponPath = $"{WeaponsFolder}/Weapon_CapitalCannon.asset";
            var capitalWeapon = AssetDatabase.LoadAssetAtPath<WeaponDefinitionSO>(capitalWeaponPath);
            if (capitalWeapon == null)
            {
                capitalWeapon = ScriptableObject.CreateInstance<WeaponDefinitionSO>();
                capitalWeapon.WeaponId = "weapon_capital_cannon";
                capitalWeapon.DisplayName = "3x3x3 Capital Siege Cannon";
                capitalWeapon.Archetype = WeaponArchetype.HeavyArtillery;
                capitalWeapon.Range = 260f;
                capitalWeapon.FireCooldownSeconds = 6.0f;
                capitalWeapon.BurstCount = 1;
                capitalWeapon.BurstIntervalSeconds = 0.15f;
                capitalWeapon.BaseDamage = 560f;
                capitalWeapon.ShieldMultiplier = 0.75f;
                capitalWeapon.HullMultiplier = 1.45f;
                capitalWeapon.ArmorPenetration = 65f;
                capitalWeapon.SmallTargetMultiplier = 0.35f;
                capitalWeapon.LargeTargetMultiplier = 1.50f;
                capitalWeapon.InternalPenetrationDepth = 9.0f;
                capitalWeapon.InternalDamageTransfer = 0.90f;
                capitalWeapon.CanRicochet = true;
                capitalWeapon.TrackingDegPerSec = 10f;
                capitalWeapon.FireAngleToleranceDeg = 4.0f;
                capitalWeapon.MinPitchDeg = -10f;
                capitalWeapon.MaxPitchDeg = 75f;
                capitalWeapon.RecoilDistance = 0.42f;
                capitalWeapon.RecoilRecoverySpeed = 2.2f;
                capitalWeapon.ProjectileSpeed = 210f;
                capitalWeapon.MaxTravelDistance = 5000f;
                capitalWeapon.PowerCostPerShot = 35f;
                capitalWeapon.AmmoCostPerShot = 18f;
                capitalWeapon.ProjectileColor = new Color(1.0f, 0.62f, 0.14f, 1f);
                capitalWeapon.ProjectileScale = new Vector3(0.55f, 0.55f, 3.6f);
                AssetDatabase.CreateAsset(capitalWeapon, capitalWeaponPath);
                changed = true;
            }

            string capitalCannonPath = $"{BlocksFolder}/turret_capital_cannon_3x3x3.asset";
            var capitalCannonDef = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(capitalCannonPath);
            if (capitalCannonDef == null)
            {
                capitalCannonDef = ScriptableObject.CreateInstance<BlockDefinitionSO>();
                capitalCannonDef.BlockId = "turret_capital_cannon_3x3x3";
                capitalCannonDef.DisplayName = "turret_capital_cannon_3x3x3";
                capitalCannonDef.Category = BlockCategory.Weapon;
                capitalCannonDef.Dimensions = new Vector3Int(3, 4, 3);
                capitalCannonDef.HasGunBase = true;
                capitalCannonDef.BakeIntoStaticHull = false;
                capitalCannonDef.Mass = 260f;
                capitalCannonDef.MaxHealth = 1650f;
                capitalCannonDef.ArmorValue = 22f;
                capitalCannonDef.PowerConsumption = 65f;
                capitalCannonDef.HeatGeneration = 45f;
                capitalCannonDef.CommandPointCost = 14;
                capitalCannonDef.SupportsEmbeddedCable = true;
                capitalCannonDef.RequiresClearTop = true;
                capitalCannonDef.WeaponDefinition = capitalWeapon;
                capitalCannonDef.Cost = new ResourceCost { Steel = 120, Copper = 60, Titanium = 85, Uranium = 15 };
                capitalCannonDef.BuildTimeSeconds = 12f;
                AssetDatabase.CreateAsset(capitalCannonDef, capitalCannonPath);
                changed = true;
            }

            // 2C. Create additional armor slope variants (1x1x1, 3x1x1, 4x1x1, 2x1x2, 4x1x2)
            var slopeSpecs = new (string id, Vector3Int dim, float mass, float hp, float armor, float ricochet, int steel)[]
            {
                ("slope_1x1x1", new Vector3Int(1, 1, 1),  6f,  95f, 18f, 20f,  4),
                ("slope_3x1x1", new Vector3Int(3, 1, 1), 18f, 260f, 22f, 30f, 10),
                ("slope_4x1x1",  new Vector3Int(4, 1, 1),  24f,  340f, 24f, 35f, 14),
                ("slope_2x1x2",  new Vector3Int(2, 1, 2),  24f,  360f, 22f, 25f, 14),
                ("slope_4x1x2",  new Vector3Int(4, 1, 2),  48f,  680f, 26f, 35f, 28),
                // Star Destroyer shallow flat slopes (Front upper 5:1, Front lower 6:1 & 7:1, Side dorsal 9:1, Side ventral 12:1 / 14:1 / 16:1)
                ("slope_5x1x1",  new Vector3Int(5, 1, 1),  70f, 2100f, 54f, 38f, 18),
                ("slope_5x1x2",  new Vector3Int(5, 1, 2), 140f, 4200f, 56f, 38f, 36),
                ("slope_6x1x1",  new Vector3Int(6, 1, 1),  84f, 2520f, 56f, 40f, 22),
                ("slope_7x1x1",  new Vector3Int(7, 1, 1),  98f, 2940f, 56f, 40f, 26),
                ("slope_9x1x1",  new Vector3Int(9, 1, 1), 126f, 3780f, 58f, 42f, 34),
                ("slope_9x1x2",  new Vector3Int(9, 1, 2), 252f, 7560f, 58f, 42f, 68),
                ("slope_12x1x1", new Vector3Int(12, 1, 1), 168f, 5040f, 58f, 43f, 44),
                ("slope_14x1x1", new Vector3Int(14, 1, 1), 196f, 5880f, 60f, 44f, 52),
                ("slope_16x1x1", new Vector3Int(16, 1, 1), 224f, 6720f, 60f, 44f, 60)
            };

            var createdSlopes = new System.Collections.Generic.List<BlockDefinitionSO>(slopeSpecs.Length);
            foreach (var spec in slopeSpecs)
            {
                string slopePath = $"{BlocksFolder}/{spec.id}.asset";
                var slopeDef = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(slopePath);
                if (slopeDef == null)
                {
                    slopeDef = ScriptableObject.CreateInstance<BlockDefinitionSO>();
                    slopeDef.BlockId = spec.id;
                    slopeDef.DisplayName = spec.id;
                    slopeDef.Category = BlockCategory.Slope;
                    slopeDef.Dimensions = spec.dim;
                    slopeDef.BakeIntoStaticHull = true;
                    slopeDef.Mass = spec.mass;
                    slopeDef.MaxHealth = spec.hp;
                    slopeDef.ArmorValue = spec.armor;
                    slopeDef.RicochetAngleBonus = spec.ricochet;
                    slopeDef.SupportsEmbeddedCable = true;
                    slopeDef.Cost = new ResourceCost { Steel = spec.steel };
                    slopeDef.BuildTimeSeconds = 1.5f;
                    AssetDatabase.CreateAsset(slopeDef, slopePath);
                    changed = true;
                }
                createdSlopes.Add(slopeDef);
            }

            // 2C-2. Create Triangle Slopes: Star Destroyer Arrowhead Triangles (1x1x2, 2x1x3, 3x1x5) & 3D Corner Triangles (1x1x1, 1x2x1, 2x1x2)
            var triSpecs = new (string id, string display, Vector3Int dim, SlopeShape shape, float mass, float hp, float armor, float ricochet, int steel)[]
            {
                ("tri_arrow_1x1x2",  "Arrowhead Slope 1x1x2",      new Vector3Int(1, 1, 2), SlopeShape.ArrowheadTriangle,  18f,  560f, 48f, 30f,  8),
                ("tri_arrow_2x1x3",  "Arrowhead Slope 2x1x3",      new Vector3Int(2, 1, 3), SlopeShape.ArrowheadTriangle,  54f, 1600f, 52f, 34f, 22),
                ("tri_arrow_3x1x5",  "Star Destroyer Slope 3x1x5", new Vector3Int(3, 1, 5), SlopeShape.ArrowheadTriangle, 135f, 3800f, 56f, 38f, 55),
                ("tri_corner_1x1x1", "Corner Triangle 1x1x1",      new Vector3Int(1, 1, 1), SlopeShape.CornerPyramid,      10f,  340f, 44f, 28f,  5),
                ("tri_corner_1x2x1", "Tall Corner Triangle 1x2x1", new Vector3Int(1, 2, 1), SlopeShape.CornerPyramid,      20f,  660f, 48f, 32f, 10),
                ("tri_corner_2x1x2",     "Wide Corner Triangle 2x1x2",      new Vector3Int(2, 1, 2), SlopeShape.CornerPyramid,         38f, 1200f, 50f, 32f, 18),
                ("tri_corner_3x1x5",     "Star Destroyer Corner 3x1x5",     new Vector3Int(3, 1, 5), SlopeShape.CornerPyramid,         72f, 2150f, 54f, 38f, 32),
                ("tri_inv_corner_2x1x2", "Inner Corner Triangle 2x1x2",     new Vector3Int(2, 1, 2), SlopeShape.InvertedCornerPyramid, 56f, 1700f, 52f, 32f, 24),
                ("tri_inv_corner_3x1x5", "Star Destroyer Inner Corner 3x1x5", new Vector3Int(3, 1, 5), SlopeShape.InvertedCornerPyramid, 160f, 4400f, 56f, 38f, 62),
                // Star Destroyer razor-flat Outer Corners, Inner Corners, and Arrowhead Edges (4:1/5:1 x 9:1 dorsal, 6:1/7:1 x 12:1/14:1/16:1 ventral)
                ("tri_corner_4x1x9",     "SD Outer Corner 4x1x9",           new Vector3Int(4, 1, 9),  SlopeShape.CornerPyramid,         180f,  5400f, 56f, 40f,  58),
                ("tri_corner_5x1x9",     "SD Outer Corner 5x1x9",           new Vector3Int(5, 1, 9),  SlopeShape.CornerPyramid,         225f,  6750f, 56f, 41f,  72),
                ("tri_corner_6x1x12",    "SD Outer Corner 6x1x12",          new Vector3Int(6, 1, 12), SlopeShape.CornerPyramid,         360f, 10800f, 58f, 42f, 110),
                ("tri_corner_7x1x14",    "SD Outer Corner 7x1x14",          new Vector3Int(7, 1, 14), SlopeShape.CornerPyramid,         490f, 14700f, 60f, 44f, 148),
                ("tri_corner_7x1x16",    "SD Outer Corner 7x1x16",          new Vector3Int(7, 1, 16), SlopeShape.CornerPyramid,         560f, 16800f, 60f, 44f, 168),
                ("tri_inv_corner_4x1x9",  "SD Inner Corner 4x1x9",          new Vector3Int(4, 1, 9),  SlopeShape.InvertedCornerPyramid, 396f, 10800f, 56f, 40f, 118),
                ("tri_inv_corner_5x1x9",  "SD Inner Corner 5x1x9",          new Vector3Int(5, 1, 9),  SlopeShape.InvertedCornerPyramid, 495f, 13500f, 56f, 41f, 148),
                ("tri_inv_corner_6x1x12", "SD Inner Corner 6x1x12",         new Vector3Int(6, 1, 12), SlopeShape.InvertedCornerPyramid, 792f, 21600f, 58f, 42f, 230),
                ("tri_inv_corner_7x1x14", "SD Inner Corner 7x1x14",         new Vector3Int(7, 1, 14), SlopeShape.InvertedCornerPyramid, 1078f, 29400f, 60f, 44f, 310),
                ("tri_inv_corner_7x1x16", "SD Inner Corner 7x1x16",         new Vector3Int(7, 1, 16), SlopeShape.InvertedCornerPyramid, 1232f, 33600f, 60f, 44f, 355),
                ("tri_arrow_4x1x9",      "SD Arrowhead Edge 4x1x9",         new Vector3Int(4, 1, 9),  SlopeShape.ArrowheadTriangle,     324f,  9360f, 56f, 40f,  96),
                ("tri_arrow_5x1x9",      "SD Arrowhead Edge 5x1x9",         new Vector3Int(5, 1, 9),  SlopeShape.ArrowheadTriangle,     405f, 11700f, 56f, 41f, 120),
                ("tri_arrow_6x1x12",     "SD Arrowhead Edge 6x1x12",        new Vector3Int(6, 1, 12), SlopeShape.ArrowheadTriangle,     648f, 18720f, 58f, 42f, 190)
            };

            foreach (var ts in triSpecs)
            {
                string triPath = $"{BlocksFolder}/{ts.id}.asset";
                var triDef = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(triPath);
                if (triDef == null)
                {
                    triDef = ScriptableObject.CreateInstance<BlockDefinitionSO>();
                    triDef.BlockId = ts.id;
                    triDef.DisplayName = ts.display;
                    triDef.Category = BlockCategory.Slope;
                    triDef.Dimensions = ts.dim;
                    triDef.SlopeShape = ts.shape;
                    triDef.BakeIntoStaticHull = true;
                    triDef.Mass = ts.mass;
                    triDef.MaxHealth = ts.hp;
                    triDef.ArmorValue = ts.armor;
                    triDef.RicochetAngleBonus = ts.ricochet;
                    triDef.SupportsEmbeddedCable = true;
                    triDef.Cost = new ResourceCost { Steel = ts.steel };
                    triDef.BuildTimeSeconds = 2f;
                    AssetDatabase.CreateAsset(triDef, triPath);
                    changed = true;
                }
                createdSlopes.Add(triDef);
            }

            // 2D. Create Physical Ammunition Logistics & Energy Weapon Multistructure Blocks
            var extraCatalogBlocks = new System.Collections.Generic.List<BlockDefinitionSO>();

            BlockDefinitionSO EnsureBlock(string id, Action<BlockDefinitionSO> configure)
            {
                string p = $"{BlocksFolder}/{id}.asset";
                var d = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(p);
                if (d == null)
                {
                    d = ScriptableObject.CreateInstance<BlockDefinitionSO>();
                    d.BlockId = id;
                    d.DisplayName = id;
                    d.Dimensions = Vector3Int.one;
                    d.BakeIntoStaticHull = true;
                    d.SupportsEmbeddedCable = true;
                    configure(d);
                    AssetDatabase.CreateAsset(d, p);
                    changed = true;
                }
                extraCatalogBlocks.Add(d);
                return d;
            }

            // Larger structural armor blocks for rapid capital ship construction
            EnsureBlock("hull_cube_2x1x1", d =>
            {
                d.Category = BlockCategory.Hull;
                d.Dimensions = new Vector3Int(2, 1, 1);
                d.Mass = 36f;
                d.MaxHealth = 1120f;
                d.ArmorValue = 48f;
                d.BuildTimeSeconds = 2f;
            });

            EnsureBlock("hull_cube_2x2x1", d =>
            {
                d.Category = BlockCategory.Hull;
                d.Dimensions = new Vector3Int(2, 2, 1);
                d.Mass = 72f;
                d.MaxHealth = 2240f;
                d.ArmorValue = 48f;
                d.BuildTimeSeconds = 4f;
            });

            EnsureBlock("hull_cube_2x2x2", d =>
            {
                d.Category = BlockCategory.Hull;
                d.Dimensions = new Vector3Int(2, 2, 2);
                d.Mass = 144f;
                d.MaxHealth = 4480f;
                d.ArmorValue = 48f;
                d.BuildTimeSeconds = 8f;
            });

            // Fragile non-explosive Shell Conveyor (links Shell Ammo Depots to Artillery/Capital/Flak ammo ports)
            EnsureBlock("ammo_conveyor_1x1x1", d =>
            {
                d.Category = BlockCategory.Utility;
                d.AmmoType = AmmoKind.Shells;
                d.IsAmmoConveyor = true;
                d.IsVolatile = false;
                d.Mass = 4f;
                d.MaxHealth = 25f;
                d.ArmorValue = 2f;
                d.Cost = new ResourceCost { Steel = 5, Copper = 4 };
                d.BuildTimeSeconds = 1f;
            });

            // Volatile Rocket / Missile Magazine Depot
            EnsureBlock("rocket_depot_1x1x1", d =>
            {
                d.Category = BlockCategory.AmmoDepot;
                d.AmmoType = AmmoKind.Rockets;
                d.AmmoCapacity = 60f;
                d.IsVolatile = true;
                d.Mass = 16f;
                d.MaxHealth = 50f;
                d.ArmorValue = 4f;
                d.Cost = new ResourceCost { Steel = 14, Copper = 8, Titanium = 4 };
                d.BuildTimeSeconds = 2f;
            });

            // Fragile non-explosive Rocket Conveyor (links Rocket Depots to Missile/Rocket Launchers)
            EnsureBlock("rocket_conveyor_1x1x1", d =>
            {
                d.Category = BlockCategory.Utility;
                d.AmmoType = AmmoKind.Rockets;
                d.IsAmmoConveyor = true;
                d.IsVolatile = false;
                d.Mass = 5f;
                d.MaxHealth = 25f;
                d.ArmorValue = 2f;
                d.Cost = new ResourceCost { Steel = 6, Copper = 5 };
                d.BuildTimeSeconds = 1f;
            });

            // Energy Weapon Base Hub (no direct stat effect — connects Energy Weapons to adjacent Upgrade Modules)
            EnsureBlock("energy_hub_1x1x1", d =>
            {
                d.Category = BlockCategory.Utility;
                d.IsMultistructureHub = true;
                d.UpgradeTarget = BlockUpgradeTarget.Weapon;
                d.Mass = 14f;
                d.MaxHealth = 110f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 12, Copper = 16, Titanium = 8 };
                d.BuildTimeSeconds = 2f;
            });

            // Energy Upgrade 1: Range (+25% Range, +14 MW, +20% shot power)
            EnsureBlock("upgrade_energy_range_1x1x1", d =>
            {
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Weapon;
                d.UpgradeStat = WeaponUpgradeStat.Range;
                d.UpgradeBonusValue = 0.25f;
                d.UpgradeShotPowerMultiplier = 0.20f;
                d.PowerConsumption = 14f;
                d.HeatGeneration = 8f;
                d.Mass = 16f;
                d.MaxHealth = 85f;
                d.ArmorValue = 6f;
                d.Cost = new ResourceCost { Steel = 20, Copper = 30, Titanium = 25 };
                d.BuildTimeSeconds = 4f;
            });

            // Energy Upgrade 2: Rate of Fire (+25% Fire Rate, +18 MW, +15% shot power)
            EnsureBlock("upgrade_energy_firerate_1x1x1", d =>
            {
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Weapon;
                d.UpgradeStat = WeaponUpgradeStat.FireRate;
                d.UpgradeBonusValue = 0.25f;
                d.UpgradeShotPowerMultiplier = 0.15f;
                d.PowerConsumption = 18f;
                d.HeatGeneration = 12f;
                d.Mass = 18f;
                d.MaxHealth = 85f;
                d.ArmorValue = 6f;
                d.Cost = new ResourceCost { Steel = 20, Copper = 35, Titanium = 25, Uranium = 4 };
                d.BuildTimeSeconds = 4.5f;
            });

            // Energy Upgrade 3: Damage (+30% Base Damage, +22 MW, +30% shot power)
            EnsureBlock("upgrade_energy_damage_1x1x1", d =>
            {
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Weapon;
                d.UpgradeStat = WeaponUpgradeStat.Damage;
                d.UpgradeBonusValue = 0.30f;
                d.UpgradeShotPowerMultiplier = 0.30f;
                d.PowerConsumption = 22f;
                d.HeatGeneration = 15f;
                d.Mass = 20f;
                d.MaxHealth = 85f;
                d.ArmorValue = 6f;
                d.Cost = new ResourceCost { Steel = 25, Copper = 30, Titanium = 30, Uranium = 8 };
                d.BuildTimeSeconds = 5f;
            });

            // Energy Upgrade 4: Armor Penetration (+18 AP & +20% Hull Mult, +16 MW, +25% shot power)
            EnsureBlock("upgrade_energy_pen_1x1x1", d =>
            {
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Weapon;
                d.UpgradeStat = WeaponUpgradeStat.ArmorPenetration;
                d.UpgradeBonusValue = 18f;
                d.UpgradeShotPowerMultiplier = 0.25f;
                d.PowerConsumption = 16f;
                d.HeatGeneration = 10f;
                d.Mass = 18f;
                d.MaxHealth = 85f;
                d.ArmorValue = 6f;
                d.Cost = new ResourceCost { Steel = 25, Copper = 25, Titanium = 35, Uranium = 6 };
                d.BuildTimeSeconds = 5f;
            });

            // 2E. Create / Sync Laser Turret (1x2x1 half-sphere, low damage) & Fixed X-Wing Laser Cannons (1x1x2 & 2x2x4, ±10° arc, high damage)
            WeaponDefinitionSO EnsureWeapon(string assetFileName, Action<WeaponDefinitionSO> configure)
            {
                string wp = $"{WeaponsFolder}/{assetFileName}.asset";
                var w = AssetDatabase.LoadAssetAtPath<WeaponDefinitionSO>(wp);
                if (w == null)
                {
                    w = ScriptableObject.CreateInstance<WeaponDefinitionSO>();
                    configure(w);
                    AssetDatabase.CreateAsset(w, wp);
                    changed = true;
                }
                return w;
            }

            // Half-sphere Laser Turret: wide firing arc & fast tracking, LOW damage per shot
            WeaponDefinitionSO laserTurretWep = EnsureWeapon("Weapon_LaserTurret", w =>
            {
                w.WeaponId = "weapon_laser_turret";
                w.DisplayName = "Laser Turret";
                w.Archetype = WeaponArchetype.LaserCannon;
                w.Range = 145f;
                w.FireCooldownSeconds = 1.25f;
                w.BurstCount = 2;
                w.BurstIntervalSeconds = 0.14f;
                w.BaseDamage = 28f;
                w.ShieldMultiplier = 1.0f;
                w.HullMultiplier = 1.05f;
                w.ArmorPenetration = 14f;
                w.SmallTargetMultiplier = 0.95f;
                w.LargeTargetMultiplier = 0.85f;
                w.InternalPenetrationDepth = 1.8f;
                w.InternalDamageTransfer = 0.25f;
                w.CanRicochet = true;
                w.TrackingDegPerSec = 55f;
                w.FireAngleToleranceDeg = 5.0f;
                w.MaxYawDeg = 180f;
                w.MinPitchDeg = -15f;
                w.MaxPitchDeg = 85f;
                w.RecoilDistance = 0.12f;
                w.RecoilRecoverySpeed = 6.5f;
                w.ProjectileSpeed = 195f;
                w.MaxTravelDistance = 5000f;
                w.PowerCostPerShot = 12f;
                w.AmmoCostPerShot = 0f;
                w.ProjectileColor = new Color(0.28f, 0.84f, 1.0f, 1f);
                w.ProjectileScale = new Vector3(0.20f, 0.20f, 2.4f);
            });

            // Sync Laser Turret balance tradeoff on existing asset
            if (laserTurretWep.BaseDamage > 35f || laserTurretWep.TrackingDegPerSec < 50f)
            {
                laserTurretWep.DisplayName = "Laser Turret";
                laserTurretWep.Range = 145f;
                laserTurretWep.FireCooldownSeconds = 1.25f;
                laserTurretWep.BurstCount = 2;
                laserTurretWep.BaseDamage = 28f;
                laserTurretWep.ArmorPenetration = 14f;
                laserTurretWep.TrackingDegPerSec = 55f;
                laserTurretWep.MaxYawDeg = 180f;
                laserTurretWep.MaxPitchDeg = 85f;
                laserTurretWep.PowerCostPerShot = 12f;
                EditorUtility.SetDirty(laserTurretWep);
                changed = true;
            }

            EnsureBlock("turret_laser_1x2x1", d =>
            {
                d.DisplayName = "Laser Turret (1x2x1)";
                d.Category = BlockCategory.Weapon;
                d.Dimensions = new Vector3Int(1, 2, 1);
                d.HasGunBase = true;
                d.BakeIntoStaticHull = false;
                d.Mass = 24f;
                d.MaxHealth = 185f;
                d.ArmorValue = 12f;
                d.PowerConsumption = 18f;
                d.HeatGeneration = 12f;
                d.CommandPointCost = 3;
                d.RequiresClearTop = true;
                d.WeaponDefinition = laserTurretWep;
                d.Cost = new ResourceCost { Steel = 22, Copper = 24, Titanium = 14 };
                d.BuildTimeSeconds = 3.5f;
            });

            // Small Fixed Laser Cannon (1x1x2 X-Wing style): ±10° arc only, HIGH damage firing out of 1x1 front face!
            WeaponDefinitionSO fixedLaserSmallWep = EnsureWeapon("Weapon_FixedLaserSmall", w =>
            {
                w.WeaponId = "weapon_fixed_laser_small";
                w.DisplayName = "Fixed Laser Cannon (1x1x2)";
                w.Archetype = WeaponArchetype.LaserCannon;
                w.Range = 185f;
                w.FireCooldownSeconds = 1.05f;
                w.BurstCount = 1;
                w.BurstIntervalSeconds = 0.12f;
                w.BaseDamage = 135f;
                w.ShieldMultiplier = 1.15f;
                w.HullMultiplier = 1.25f;
                w.ArmorPenetration = 34f;
                w.SmallTargetMultiplier = 0.95f;
                w.LargeTargetMultiplier = 1.20f;
                w.InternalPenetrationDepth = 3.6f;
                w.InternalDamageTransfer = 0.55f;
                w.CanRicochet = true;
                w.TrackingDegPerSec = 32f;
                w.FireAngleToleranceDeg = 3.5f;
                w.MaxYawDeg = 10f;
                w.MinPitchDeg = -10f;
                w.MaxPitchDeg = 10f;
                w.RecoilDistance = 0.12f;
                w.RecoilRecoverySpeed = 7.0f;
                w.ProjectileSpeed = 220f;
                w.MaxTravelDistance = 5000f;
                w.PowerCostPerShot = 22f;
                w.AmmoCostPerShot = 0f;
                w.ProjectileColor = new Color(0.24f, 0.90f, 1.0f, 1f);
                w.ProjectileScale = new Vector3(0.28f, 0.28f, 3.2f);
            });

            if (fixedLaserSmallWep.BaseDamage < 120f || fixedLaserSmallWep.BurstCount != 1)
            {
                fixedLaserSmallWep.DisplayName = "Fixed Laser Cannon (1x1x2)";
                fixedLaserSmallWep.Range = 185f;
                fixedLaserSmallWep.FireCooldownSeconds = 1.05f;
                fixedLaserSmallWep.BurstCount = 1;
                fixedLaserSmallWep.BaseDamage = 135f;
                fixedLaserSmallWep.ArmorPenetration = 34f;
                fixedLaserSmallWep.HullMultiplier = 1.25f;
                fixedLaserSmallWep.InternalPenetrationDepth = 3.6f;
                fixedLaserSmallWep.TrackingDegPerSec = 32f;
                fixedLaserSmallWep.MaxYawDeg = 10f;
                fixedLaserSmallWep.MinPitchDeg = -10f;
                fixedLaserSmallWep.MaxPitchDeg = 10f;
                fixedLaserSmallWep.PowerCostPerShot = 22f;
                EditorUtility.SetDirty(fixedLaserSmallWep);
                changed = true;
            }

            var fixedSmallBlock = EnsureBlock("laser_array_small_1x2x1", d =>
            {
                d.DisplayName = "Fixed Laser (1x1x2)";
                d.Category = BlockCategory.Weapon;
                d.Dimensions = new Vector3Int(1, 1, 2);
                d.HasGunBase = false;
                d.BakeIntoStaticHull = true;
                d.Mass = 24f;
                d.MaxHealth = 220f;
                d.ArmorValue = 14f;
                d.PowerConsumption = 22f;
                d.HeatGeneration = 16f;
                d.CommandPointCost = 2;
                d.RequiresClearTop = false;
                d.WeaponDefinition = fixedLaserSmallWep;
                d.Cost = new ResourceCost { Steel = 24, Copper = 28, Titanium = 16 };
                d.BuildTimeSeconds = 3.5f;
            });

            if (fixedSmallBlock.Dimensions != new Vector3Int(1, 1, 2))
            {
                fixedSmallBlock.Dimensions = new Vector3Int(1, 1, 2);
                fixedSmallBlock.DisplayName = "Fixed Laser (1x1x2)";
                EditorUtility.SetDirty(fixedSmallBlock);
                changed = true;
            }

            // Heavy Fixed Laser Cannon (2x2x4): ±10° arc only, MASSIVE spinal damage firing out of 2x2 front face!
            WeaponDefinitionSO fixedLaserLargeWep = EnsureWeapon("Weapon_FixedLaserLarge", w =>
            {
                w.WeaponId = "weapon_fixed_laser_large";
                w.DisplayName = "Heavy Fixed Laser Cannon (2x2x4)";
                w.Archetype = WeaponArchetype.LaserCannon;
                w.Range = 260f;
                w.FireCooldownSeconds = 2.0f;
                w.BurstCount = 1;
                w.BurstIntervalSeconds = 0.16f;
                w.BaseDamage = 520f;
                w.ShieldMultiplier = 1.20f;
                w.HullMultiplier = 1.45f;
                w.ArmorPenetration = 62f;
                w.SmallTargetMultiplier = 0.45f;
                w.LargeTargetMultiplier = 1.50f;
                w.InternalPenetrationDepth = 8.5f;
                w.InternalDamageTransfer = 0.85f;
                w.CanRicochet = true;
                w.TrackingDegPerSec = 18f;
                w.FireAngleToleranceDeg = 3.5f;
                w.MaxYawDeg = 10f;
                w.MinPitchDeg = -10f;
                w.MaxPitchDeg = 10f;
                w.RecoilDistance = 0.16f;
                w.RecoilRecoverySpeed = 4.5f;
                w.ProjectileSpeed = 245f;
                w.MaxTravelDistance = 5000f;
                w.PowerCostPerShot = 58f;
                w.AmmoCostPerShot = 0f;
                w.ProjectileColor = new Color(0.20f, 0.86f, 1.0f, 1f);
                w.ProjectileScale = new Vector3(0.48f, 0.48f, 4.8f);
            });

            if (fixedLaserLargeWep.BaseDamage < 480f || fixedLaserLargeWep.BurstCount != 1)
            {
                fixedLaserLargeWep.DisplayName = "Heavy Fixed Laser Cannon (2x2x4)";
                fixedLaserLargeWep.Range = 260f;
                fixedLaserLargeWep.FireCooldownSeconds = 2.0f;
                fixedLaserLargeWep.BurstCount = 1;
                fixedLaserLargeWep.BaseDamage = 520f;
                fixedLaserLargeWep.ArmorPenetration = 62f;
                fixedLaserLargeWep.HullMultiplier = 1.45f;
                fixedLaserLargeWep.InternalPenetrationDepth = 8.5f;
                fixedLaserLargeWep.TrackingDegPerSec = 18f;
                fixedLaserLargeWep.MaxYawDeg = 10f;
                fixedLaserLargeWep.MinPitchDeg = -10f;
                fixedLaserLargeWep.MaxPitchDeg = 10f;
                fixedLaserLargeWep.PowerCostPerShot = 58f;
                EditorUtility.SetDirty(fixedLaserLargeWep);
                changed = true;
            }

            var fixedLargeBlock = EnsureBlock("laser_array_large_2x4x2", d =>
            {
                d.DisplayName = "Heavy Fixed Laser (2x2x4)";
                d.Category = BlockCategory.Weapon;
                d.Dimensions = new Vector3Int(2, 2, 4);
                d.HasGunBase = false;
                d.BakeIntoStaticHull = true;
                d.Mass = 190f;
                d.MaxHealth = 1280f;
                d.ArmorValue = 22f;
                d.PowerConsumption = 60f;
                d.HeatGeneration = 42f;
                d.CommandPointCost = 16;
                d.RequiresClearTop = false;
                d.WeaponDefinition = fixedLaserLargeWep;
                d.Cost = new ResourceCost { Steel = 110, Copper = 95, Titanium = 75, Uranium = 14 };
                d.BuildTimeSeconds = 10f;
            });

            if (fixedLargeBlock.Dimensions != new Vector3Int(2, 2, 4))
            {
                fixedLargeBlock.Dimensions = new Vector3Int(2, 2, 4);
                fixedLargeBlock.DisplayName = "Heavy Fixed Laser (2x2x4)";
                EditorUtility.SetDirty(fixedLargeBlock);
                changed = true;
            }

            // 2F. Create Internal Reaction-Wheel Gyroscope Stabilizers (sleek high turn-rate without exterior side thrusters)
            EnsureBlock("gyro_small_1x1x1", d =>
            {
                d.DisplayName = "Gyroscope (1x1x1)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = Vector3Int.one;
                d.BakeIntoStaticHull = true;
                d.GyroTorque = 650f;
                d.PowerConsumption = 10f;
                d.HeatGeneration = 4f;
                d.CommandPointCost = 1;
                d.Mass = 18f;
                d.MaxHealth = 130f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 16, Copper = 14, Titanium = 10 };
                d.BuildTimeSeconds = 2.5f;
            });

            EnsureBlock("gyro_heavy_2x2x2", d =>
            {
                d.DisplayName = "Capital Gyroscope (2x2x2)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = new Vector3Int(2, 2, 2);
                d.BakeIntoStaticHull = true;
                d.GyroTorque = 6200f;
                d.PowerConsumption = 38f;
                d.HeatGeneration = 16f;
                d.CommandPointCost = 4;
                d.Mass = 145f;
                d.MaxHealth = 780f;
                d.ArmorValue = 16f;
                d.Cost = new ResourceCost { Steel = 85, Copper = 75, Titanium = 60, Uranium = 6 };
                d.BuildTimeSeconds = 7.5f;
            });

            // 2G. Create 2x2x2 Dreadnought Shield Generator & Shield Multistructure Hub + 4 Shield Upgrade Modules
            EnsureBlock("shield_dreadnought_2x2x2", d =>
            {
                d.DisplayName = "Dreadnought Shield (2x2x2)";
                d.Category = BlockCategory.Shield;
                d.Dimensions = new Vector3Int(2, 2, 2);
                d.BakeIntoStaticHull = true;
                d.ShieldCapacity = 4200f;
                d.PowerConsumption = 95f;
                d.HeatGeneration = 30f;
                d.CommandPointCost = 24;
                d.Mass = 160f;
                d.MaxHealth = 950f;
                d.ArmorValue = 16f;
                d.Cost = new ResourceCost { Steel = 110, Copper = 95, Titanium = 80, Uranium = 14 };
                d.BuildTimeSeconds = 9f;
            });

            EnsureBlock("shield_hub_1x1x1", d =>
            {
                d.DisplayName = "Shield Hub (1x1x1)";
                d.Category = BlockCategory.Utility;
                d.IsMultistructureHub = true;
                d.UpgradeTarget = BlockUpgradeTarget.Shield;
                d.Mass = 14f;
                d.MaxHealth = 130f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 12, Copper = 18, Titanium = 10 };
                d.BuildTimeSeconds = 2f;
            });

            EnsureBlock("upgrade_shield_capacity_1x1x1", d =>
            {
                d.DisplayName = "Shield Capacitor (+35% Cap)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Shield;
                d.ShieldUpgradeStat = ShieldUpgradeStat.Capacity;
                d.UpgradeBonusValue = 0.35f;
                d.PowerConsumption = 18f;
                d.HeatGeneration = 8f;
                d.Mass = 20f;
                d.MaxHealth = 105f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 22, Copper = 28, Titanium = 24 };
                d.BuildTimeSeconds = 4f;
            });

            EnsureBlock("upgrade_shield_regen_1x1x1", d =>
            {
                d.DisplayName = "Shield Recharge Coil (+40% Regen)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Shield;
                d.ShieldUpgradeStat = ShieldUpgradeStat.RechargeRate;
                d.UpgradeBonusValue = 0.40f;
                d.PowerConsumption = 20f;
                d.HeatGeneration = 12f;
                d.Mass = 18f;
                d.MaxHealth = 100f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 20, Copper = 34, Titanium = 24, Uranium = 4 };
                d.BuildTimeSeconds = 4.5f;
            });

            EnsureBlock("upgrade_shield_resist_1x1x1", d =>
            {
                d.DisplayName = "Shield Hardener (+18% Resist)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Shield;
                d.ShieldUpgradeStat = ShieldUpgradeStat.DamageResistance;
                d.UpgradeBonusValue = 0.18f;
                d.PowerConsumption = 22f;
                d.HeatGeneration = 10f;
                d.Mass = 22f;
                d.MaxHealth = 115f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 26, Copper = 30, Titanium = 32, Uranium = 6 };
                d.BuildTimeSeconds = 5f;
            });

            EnsureBlock("upgrade_shield_reboot_1x1x1", d =>
            {
                d.DisplayName = "Shield Reboot Relay (Fast Reboot)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Shield;
                d.ShieldUpgradeStat = ShieldUpgradeStat.FastReboot;
                d.UpgradeBonusValue = 0.25f;
                d.PowerConsumption = 18f;
                d.HeatGeneration = 10f;
                d.Mass = 16f;
                d.MaxHealth = 100f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 20, Copper = 30, Titanium = 26, Uranium = 4 };
                d.BuildTimeSeconds = 4.5f;
            });

            // 2F. Multi-Size Thrusters with Realistic Spool Ramp-Up Time (1x1x3, 2x2x4, 3x3x9)
            EnsureBlock("engine_medium_1x1x3", d =>
            {
                d.DisplayName = "Medium Plasma Thruster (1x1x3)";
                d.Category = BlockCategory.Engine;
                d.Dimensions = new Vector3Int(1, 1, 3);
                d.ThrustForce = 260f;
                d.ThrusterRampUpSeconds = 1.6f;
                d.PowerConsumption = 30f;
                d.HeatGeneration = 14f;
                d.CommandPointCost = 3;
                d.RequiresClearBack = true;
                d.Mass = 42f;
                d.MaxHealth = 320f;
                d.ArmorValue = 12f;
                d.Cost = new ResourceCost { Steel = 28, Copper = 22, Titanium = 14 };
                d.BuildTimeSeconds = 4.5f;
            });

            EnsureBlock("engine_heavy_2x2x4", d =>
            {
                d.DisplayName = "Heavy Fusion Drive (2x2x4)";
                d.Category = BlockCategory.Engine;
                d.Dimensions = new Vector3Int(2, 2, 4);
                d.ThrustForce = 1250f;
                d.ThrusterRampUpSeconds = 3.2f;
                d.PowerConsumption = 110f;
                d.HeatGeneration = 42f;
                d.CommandPointCost = 14;
                d.RequiresClearBack = true;
                d.Mass = 210f;
                d.MaxHealth = 1350f;
                d.ArmorValue = 18f;
                d.Cost = new ResourceCost { Steel = 95, Copper = 75, Titanium = 65, Uranium = 14 };
                d.BuildTimeSeconds = 11f;
            });

            EnsureBlock("engine_capital_3x3x9", d =>
            {
                d.DisplayName = "Capital Dreadnought Drive (3x3x9)";
                d.Category = BlockCategory.Engine;
                d.Dimensions = new Vector3Int(3, 3, 9);
                d.ThrustForce = 6200f;
                d.ThrusterRampUpSeconds = 6.0f;
                d.PowerConsumption = 380f;
                d.HeatGeneration = 130f;
                d.CommandPointCost = 36;
                d.RequiresClearBack = true;
                d.Mass = 980f;
                d.MaxHealth = 4800f;
                d.ArmorValue = 26f;
                d.Cost = new ResourceCost { Steel = 380, Copper = 260, Titanium = 240, Uranium = 70 };
                d.BuildTimeSeconds = 26f;
            });

            // 2G. Thruster Multistructure Hub + 4 Thruster Enhancer Modules
            EnsureBlock("thruster_hub_1x1x1", d =>
            {
                d.DisplayName = "Thruster Manifold Hub";
                d.Category = BlockCategory.Utility;
                d.IsMultistructureHub = true;
                d.UpgradeTarget = BlockUpgradeTarget.Engine;
                d.Mass = 16f;
                d.MaxHealth = 135f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 18, Copper = 18, Titanium = 14 };
                d.BuildTimeSeconds = 3f;
            });

            EnsureBlock("upgrade_thruster_boost_1x1x1", d =>
            {
                d.DisplayName = "Thruster Afterburner (+25% Thrust)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Engine;
                d.ThrusterUpgradeStat = ThrusterUpgradeStat.ThrustBoost;
                d.UpgradeBonusValue = 0.25f;
                d.PowerConsumption = 22f;
                d.HeatGeneration = 14f;
                d.Mass = 20f;
                d.MaxHealth = 115f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 22, Copper = 24, Titanium = 24, Uranium = 4 };
                d.BuildTimeSeconds = 4f;
            });

            EnsureBlock("upgrade_thruster_ramp_1x1x1", d =>
            {
                d.DisplayName = "Thruster Spool Capacitor (-28% Ramp)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Engine;
                d.ThrusterUpgradeStat = ThrusterUpgradeStat.RampUpSpeed;
                d.UpgradeBonusValue = 0.28f;
                d.PowerConsumption = 16f;
                d.HeatGeneration = 10f;
                d.Mass = 16f;
                d.MaxHealth = 105f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 18, Copper = 30, Titanium = 22 };
                d.BuildTimeSeconds = 4f;
            });

            EnsureBlock("upgrade_thruster_efficiency_1x1x1", d =>
            {
                d.DisplayName = "Thruster Cooling Coil (+18% Thrust / -Heat)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Engine;
                d.ThrusterUpgradeStat = ThrusterUpgradeStat.Efficiency;
                d.UpgradeBonusValue = 0.18f;
                d.PowerConsumption = 8f;
                d.HeatDissipation = 16f;
                d.Mass = 18f;
                d.MaxHealth = 110f;
                d.ArmorValue = 9f;
                d.Cost = new ResourceCost { Steel = 20, Copper = 26, Titanium = 20 };
                d.BuildTimeSeconds = 4f;
            });

            EnsureBlock("upgrade_thruster_vector_1x1x1", d =>
            {
                d.DisplayName = "Thruster Vector Gimbal (+240 Turn)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Engine;
                d.ThrusterUpgradeStat = ThrusterUpgradeStat.VectorTorque;
                d.UpgradeBonusValue = 240f;
                d.PowerConsumption = 18f;
                d.HeatGeneration = 8f;
                d.Mass = 22f;
                d.MaxHealth = 120f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 24, Copper = 22, Titanium = 28 };
                d.BuildTimeSeconds = 4.5f;
            });

            // 2H. Large BAR-Style Fusion Reactors (2x2x2, 3x3x3, 5x5x5) & Reactor Multistructure Hub + Upgrades
            EnsureBlock("reactor_fusion_medium_2x2x2", d =>
            {
                d.DisplayName = "Medium Fusion Reactor (2x2x2)";
                d.Category = BlockCategory.Reactor;
                d.Dimensions = new Vector3Int(2, 2, 2);
                d.PowerGeneration = 960f;
                d.HeatGeneration = 110f;
                d.CommandPointCost = 12;
                d.IsVolatile = true;
                d.Mass = 140f;
                d.MaxHealth = 720f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 90, Copper = 110, Titanium = 65, Uranium = 45 };
                d.BuildTimeSeconds = 6f;
            });

            EnsureBlock("reactor_fusion_heavy_3x3x3", d =>
            {
                d.DisplayName = "Heavy Fusion Reactor (3x3x3)";
                d.Category = BlockCategory.Reactor;
                d.Dimensions = new Vector3Int(3, 3, 3);
                d.PowerGeneration = 4320f;
                d.HeatGeneration = 360f;
                d.CommandPointCost = 28;
                d.IsVolatile = true;
                d.Mass = 400f;
                d.MaxHealth = 1850f;
                d.ArmorValue = 14f;
                d.Cost = new ResourceCost { Steel = 240, Copper = 280, Titanium = 190, Uranium = 130 };
                d.BuildTimeSeconds = 14f;
            });

            EnsureBlock("reactor_fusion_capital_5x5x5", d =>
            {
                d.DisplayName = "Capital Fusion Core (5x5x5)";
                d.Category = BlockCategory.Reactor;
                d.Dimensions = new Vector3Int(5, 5, 5);
                d.PowerGeneration = 28000f;
                d.HeatGeneration = 1500f;
                d.CommandPointCost = 65;
                d.IsVolatile = true;
                d.Mass = 1500f;
                d.MaxHealth = 5400f;
                d.ArmorValue = 18f;
                d.Cost = new ResourceCost { Steel = 760, Copper = 880, Titanium = 680, Uranium = 480 };
                d.BuildTimeSeconds = 28f;
            });

            EnsureBlock("reactor_hub_1x1x1", d =>
            {
                d.DisplayName = "Reactor Manifold Hub";
                d.Category = BlockCategory.Utility;
                d.IsMultistructureHub = true;
                d.UpgradeTarget = BlockUpgradeTarget.Reactor;
                d.BuiltInPowerTransferCapacity = 1200f;
                d.Mass = 16f;
                d.MaxHealth = 150f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 16, Copper = 22, Titanium = 14 };
                d.BuildTimeSeconds = 2.5f;
            });

            EnsureBlock("upgrade_reactor_output_1x1x1", d =>
            {
                d.DisplayName = "Reactor Overcharger (+25% / max +55MW)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Reactor;
                d.ReactorUpgradeStat = ReactorUpgradeStat.PowerOutput;
                d.UpgradeBonusValue = 0.25f;
                d.UpgradeMaxFlatGain = 55f;
                d.HeatGeneration = 14f;
                d.Mass = 20f;
                d.MaxHealth = 115f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 22, Copper = 28, Titanium = 22, Uranium = 6 };
                d.BuildTimeSeconds = 4f;
            });

            EnsureBlock("upgrade_reactor_cooling_1x1x1", d =>
            {
                d.DisplayName = "Reactor Cryo Cooler (-25% Heat)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Reactor;
                d.ReactorUpgradeStat = ReactorUpgradeStat.HeatCooling;
                d.UpgradeBonusValue = 0.25f;
                d.UpgradeMaxFlatGain = 25f;
                d.HeatDissipation = 22f;
                d.Mass = 18f;
                d.MaxHealth = 115f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 20, Copper = 26, Titanium = 20 };
                d.BuildTimeSeconds = 3.5f;
            });

            EnsureBlock("upgrade_reactor_containment_1x1x1", d =>
            {
                d.DisplayName = "Containment Coil (+30% HP / -Blast)";
                d.Category = BlockCategory.Utility;
                d.UpgradeTarget = BlockUpgradeTarget.Reactor;
                d.ReactorUpgradeStat = ReactorUpgradeStat.Containment;
                d.UpgradeBonusValue = 0.30f;
                d.UpgradeMaxFlatGain = 240f;
                d.HeatGeneration = 4f;
                d.Mass = 24f;
                d.MaxHealth = 160f;
                d.ArmorValue = 14f;
                d.Cost = new ResourceCost { Steel = 28, Copper = 22, Titanium = 30, Uranium = 4 };
                d.BuildTimeSeconds = 4.5f;
            });

            // 2F. Cargo Holds (2x2x2 minimum — no 1x1x1 filler crates), Cargo Conveyor, and Exterior Cargo/Construction Bays
            EnsureBlock("cargo_hold_2x2x2", d =>
            {
                d.DisplayName = "Cargo Hold (2x2x2)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = new Vector3Int(2, 2, 2);
                d.AmmoType = AmmoKind.Cargo;
                d.AmmoCapacity = 2400f;
                d.IsVolatile = false;
                d.Mass = 95f;
                d.MaxHealth = 420f;
                d.ArmorValue = 6f;
                d.Cost = new ResourceCost { Steel = 45, Copper = 12, Titanium = 8 };
                d.BuildTimeSeconds = 4f;
            });

            EnsureBlock("cargo_hold_large_3x2x4", d =>
            {
                d.DisplayName = "Large Cargo Hold (3x2x4)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = new Vector3Int(3, 2, 4);
                d.AmmoType = AmmoKind.Cargo;
                d.AmmoCapacity = 10800f;
                d.IsVolatile = false;
                d.Mass = 240f;
                d.MaxHealth = 1050f;
                d.ArmorValue = 8f;
                d.Cost = new ResourceCost { Steel = 120, Copper = 28, Titanium = 24 };
                d.BuildTimeSeconds = 9f;
            });

            EnsureBlock("cargo_hold_capital_4x3x6", d =>
            {
                d.DisplayName = "Capital Cargo Vault (4x3x6)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = new Vector3Int(4, 3, 6);
                d.AmmoType = AmmoKind.Cargo;
                d.AmmoCapacity = 43200f;
                d.IsVolatile = false;
                d.Mass = 640f;
                d.MaxHealth = 2800f;
                d.ArmorValue = 10f;
                d.Cost = new ResourceCost { Steel = 320, Copper = 75, Titanium = 70 };
                d.BuildTimeSeconds = 20f;
            });

            EnsureBlock("cargo_conveyor_1x1x1", d =>
            {
                d.DisplayName = "Cargo Conveyor (1x1x1)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = Vector3Int.one;
                d.AmmoType = AmmoKind.Cargo;
                d.IsAmmoConveyor = true;
                d.IsVolatile = false;
                d.Mass = 6f;
                d.MaxHealth = 45f;
                d.ArmorValue = 2f;
                d.Cost = new ResourceCost { Steel = 6, Copper = 4 };
                d.BuildTimeSeconds = 1f;
            });

            EnsureBlock("cargo_bay_exterior_2x2x2", d =>
            {
                d.DisplayName = "Exterior Cargo Bay (2x2x2)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = new Vector3Int(2, 2, 2);
                d.AmmoType = AmmoKind.Cargo;
                d.IsCargoBay = true;
                d.RequiresClearFront = true;
                d.IsVolatile = false;
                d.PowerConsumption = 35f;
                d.HeatGeneration = 10f;
                d.CommandPointCost = 8;
                d.Mass = 110f;
                d.MaxHealth = 680f;
                d.ArmorValue = 14f;
                d.Cost = new ResourceCost { Steel = 85, Copper = 55, Titanium = 45 };
                d.BuildTimeSeconds = 6f;
            });

            EnsureBlock("cargo_bay_capital_3x2x3", d =>
            {
                d.DisplayName = "Capital Construction Bay (3x2x3)";
                d.Category = BlockCategory.Utility;
                d.Dimensions = new Vector3Int(3, 2, 3);
                d.AmmoType = AmmoKind.Cargo;
                d.IsCargoBay = true;
                d.RequiresClearFront = true;
                d.IsVolatile = false;
                d.PowerConsumption = 90f;
                d.HeatGeneration = 24f;
                d.CommandPointCost = 18;
                d.Mass = 260f;
                d.MaxHealth = 1650f;
                d.ArmorValue = 18f;
                d.Cost = new ResourceCost { Steel = 210, Copper = 140, Titanium = 120, Uranium = 12 };
                d.BuildTimeSeconds = 13f;
            });

            // 3. Register new blocks into BlockCatalog.asset if missing
            var catalog = AssetDatabase.LoadAssetAtPath<BlockCatalogSO>(CatalogPath);
            if (catalog != null)
            {
                var so = new SerializedObject(catalog);
                SerializedProperty listProp = so.FindProperty("blocks");
                if (listProp != null && listProp.isArray)
                {
                    if (EnsureInCatalogList(listProp, conduitDef)) changed = true;
                    if (EnsureInCatalogList(listProp, bridgeDef)) changed = true;
                    if (EnsureInCatalogList(listProp, capitalCannonDef)) changed = true;
                    for (int s = 0; s < createdSlopes.Count; s++)
                    {
                        if (EnsureInCatalogList(listProp, createdSlopes[s])) changed = true;
                    }
                    for (int e = 0; e < extraCatalogBlocks.Count; e++)
                    {
                        if (EnsureInCatalogList(listProp, extraCatalogBlocks[e])) changed = true;
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(catalog);
                }
            }

            // 4. Configure default Command Points, Power, and Categories on existing blocks if unset
            string[] blockGuids = AssetDatabase.FindAssets("t:BlockDefinitionSO", new[] { "Assets/_Project/Data" });
            foreach (string guid in blockGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var def = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(path);
                if (def == null) continue;

                string id = (def.BlockId ?? def.name ?? string.Empty).ToLowerInvariant();
                bool dirty = false;

                bool isHubOrUpgrade = def.IsMultistructureHub
                                      || def.UpgradeTarget != BlockUpgradeTarget.None
                                      || id.Contains("hub")
                                      || id.Contains("upgrade");

                if (isHubOrUpgrade)
                {
                    if (def.Category != BlockCategory.Utility) { def.Category = BlockCategory.Utility; dirty = true; }
                    if (id.Contains("shield") && def.CommandPointCost == 3) { def.CommandPointCost = 0; dirty = true; }
                    if (id.Contains("reactor") && def.PowerGeneration > 0f) { def.PowerGeneration = 0f; dirty = true; }
                }
                else if (id.Contains("cockpit") && def.CommandPointGeneration == 0)
                {
                    def.CommandPointGeneration = 16;
                    if (def.PowerGeneration < 15f) def.PowerGeneration = 15f;
                    dirty = true;
                }
                else if (id.Contains("bridge") && def.CommandPointGeneration == 0)
                {
                    def.CommandPointGeneration = 56;
                    dirty = true;
                }
                else if (id.Contains("engine") && def.CommandPointCost == 0)
                {
                    def.CommandPointCost = 2;
                    dirty = true;
                }
                else if (id.Contains("shield"))
                {
                    if (def.Category != BlockCategory.Shield) { def.Category = BlockCategory.Shield; dirty = true; }
                    if (def.CommandPointCost == 0) { def.CommandPointCost = 3; dirty = true; }
                }
                else if (id.Contains("ammo") && !id.Contains("conveyor"))
                {
                    if (def.Category != BlockCategory.AmmoDepot) { def.Category = BlockCategory.AmmoDepot; dirty = true; }
                    if (!def.IsVolatile) { def.IsVolatile = true; dirty = true; }
                    if (def.AmmoType == AmmoKind.None) { def.AmmoType = AmmoKind.Shells; dirty = true; }
                }
                else if (id.Contains("reactor"))
                {
                    if (def.PowerGeneration <= 60f) { def.PowerGeneration = 80f; dirty = true; }
                }
                else if (id.Contains("conduit"))
                {
                    if (def.Category != BlockCategory.PowerConduit) { def.Category = BlockCategory.PowerConduit; dirty = true; }
                    if (def.BuiltInPowerTransferCapacity < 2500f) { def.BuiltInPowerTransferCapacity = 2500f; dirty = true; }
                }
                else if (id.Contains("turret") || def.Category == BlockCategory.Weapon)
                {
                    if (def.CommandPointCost == 0)
                    {
                        if (id.Contains("artillery")) { def.CommandPointCost = 4; def.PowerConsumption = Mathf.Max(def.PowerConsumption, 16f); }
                        else if (id.Contains("ion")) { def.CommandPointCost = 3; def.PowerConsumption = Mathf.Max(def.PowerConsumption, 18f); }
                        else if (id.Contains("flak")) { def.CommandPointCost = 2; def.PowerConsumption = Mathf.Min(def.PowerConsumption > 0 ? def.PowerConsumption : 8f, 10f); }
                        else { def.CommandPointCost = 3; def.PowerConsumption = Mathf.Max(def.PowerConsumption, 10f); }
                        dirty = true;
                    }

                    // Upgrade all turreted weapons (non-fixed casemates) to include a lower Gun Base block (1x2x1 / 3x4x3)
                    bool isFixedCasemate = id.Contains("laser_array") || (def.WeaponDefinition != null && def.WeaponDefinition.IsFixedArc);
                    if (!isFixedCasemate && def.WeaponDefinition != null && def.WeaponDefinition.MaxYawDeg <= 0.01f)
                    {
                        def.WeaponDefinition.MaxYawDeg = 180f;
                        EditorUtility.SetDirty(def.WeaponDefinition);
                        changed = true;
                    }
                    if (!isFixedCasemate)
                    {
                        if (!def.HasGunBase)
                        {
                            def.HasGunBase = true;
                            dirty = true;
                        }
                        if (def.Dimensions == new Vector3Int(1, 1, 1))
                        {
                            def.Dimensions = new Vector3Int(1, 2, 1);
                            dirty = true;
                        }
                        else if (def.Dimensions == new Vector3Int(3, 3, 3))
                        {
                            def.Dimensions = new Vector3Int(3, 4, 3);
                            dirty = true;
                        }
                    }
                }

                if (dirty)
                {
                    EditorUtility.SetDirty(def);
                    changed = true;
                }
            }

            // 5. Coherent Armor / HP / Mass & Reduced Weapon AP / Internal-Penetration Balance Pass
            if (SyncBalancedBlockAndWeaponStats(blockGuids))
            {
                changed = true;
            }

            if (changed)
            {
                AssetDatabase.SaveAssets();
            }
            return changed;
        }

        private static bool SyncBalancedBlockAndWeaponStats(string[] blockGuids)
        {
            bool changed = false;

            bool ApplyBlockStats(BlockDefinitionSO d, float mass, float hp, float armor, float? ricochet = null)
            {
                bool dDirty = false;
                if (Mathf.Abs(d.Mass - mass) > 0.05f) { d.Mass = mass; dDirty = true; }
                if (Mathf.Abs(d.MaxHealth - hp) > 0.05f) { d.MaxHealth = hp; dDirty = true; }
                if (Mathf.Abs(d.ArmorValue - armor) > 0.05f) { d.ArmorValue = armor; dDirty = true; }
                if (ricochet.HasValue && Mathf.Abs(d.RicochetAngleBonus - ricochet.Value) > 0.05f)
                {
                    d.RicochetAngleBonus = ricochet.Value;
                    dDirty = true;
                }
                if (dDirty) EditorUtility.SetDirty(d);
                return dDirty;
            }

            bool ApplyWeaponCombat(WeaponDefinitionSO w, float baseDmg, float ap, float penDepth)
            {
                if (w == null) return false;
                bool wDirty = false;
                if (Mathf.Abs(w.BaseDamage - baseDmg) > 0.05f) { w.BaseDamage = baseDmg; wDirty = true; }
                if (Mathf.Abs(w.ArmorPenetration - ap) > 0.05f) { w.ArmorPenetration = ap; wDirty = true; }
                if (Mathf.Abs(w.InternalPenetrationDepth - penDepth) > 0.05f) { w.InternalPenetrationDepth = penDepth; wDirty = true; }
                if (wDirty) EditorUtility.SetDirty(w);
                return wDirty;
            }

            foreach (string guid in blockGuids)
            {
                var d = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (d == null) continue;
                string id = (d.BlockId ?? d.name ?? string.Empty).ToLowerInvariant();

                // Armor & Slopes: thick, high HP & high armor so capital duels last 30-90s of real armor stripping
                if (id == "hull_cube_1x1x1") { if (ApplyBlockStats(d, 18f, 560f, 48f, 0f)) changed = true; }
                else if (id == "hull_cube_2x1x1") { if (ApplyBlockStats(d, 36f, 1120f, 48f, 0f)) changed = true; }
                else if (id == "hull_cube_2x2x1") { if (ApplyBlockStats(d, 72f, 2240f, 48f, 0f)) changed = true; }
                else if (id == "hull_cube_2x2x2") { if (ApplyBlockStats(d, 144f, 4480f, 48f, 0f)) changed = true; }
                else if (id == "slope_1x1x1") { if (ApplyBlockStats(d, 14f, 440f, 46f, 22f)) changed = true; }
                else if (id == "slope_2x1x1") { if (ApplyBlockStats(d, 28f, 880f, 50f, 28f)) changed = true; }
                else if (id == "slope_3x1x1") { if (ApplyBlockStats(d, 42f, 1280f, 52f, 32f)) changed = true; }
                else if (id == "slope_4x1x1") { if (ApplyBlockStats(d, 56f, 1680f, 54f, 36f)) changed = true; }
                else if (id == "slope_2x1x2") { if (ApplyBlockStats(d, 54f, 1620f, 52f, 28f)) changed = true; }
                else if (id == "slope_4x1x2") { if (ApplyBlockStats(d, 108f, 3100f, 58f, 36f)) changed = true; }

                // Internal Systems: fragile & lighter — must be protected inside armor!
                else if (id.Contains("cockpit")) { if (ApplyBlockStats(d, 16f, 320f, 18f)) changed = true; }
                else if (id.Contains("command_bridge")) { if (ApplyBlockStats(d, 64f, 920f, 24f)) changed = true; }
                else if (id == "reactor_fusion_medium_2x2x2") { if (ApplyBlockStats(d, 140f, 720f, 10f)) changed = true; }
                else if (id == "reactor_fusion_heavy_3x3x3") { if (ApplyBlockStats(d, 400f, 1850f, 14f)) changed = true; }
                else if (id == "reactor_fusion_capital_5x5x5") { if (ApplyBlockStats(d, 1500f, 5400f, 18f)) changed = true; }
                else if (id == "reactor_fusion_super_9x9x9") { if (ApplyBlockStats(d, 5200f, 18500f, 24f)) changed = true; }
                else if (id == "reactor_fusion_omega_11x11x11") { if (ApplyBlockStats(d, 8900f, 32000f, 28f)) changed = true; }
                else if (id == "reactor_hub_1x1x1") { if (ApplyBlockStats(d, 16f, 150f, 10f)) changed = true; }
                else if (id == "upgrade_reactor_output_1x1x1") { if (ApplyBlockStats(d, 20f, 115f, 8f)) changed = true; }
                else if (id == "upgrade_reactor_cooling_1x1x1") { if (ApplyBlockStats(d, 18f, 115f, 8f)) changed = true; }
                else if (id == "upgrade_reactor_containment_1x1x1") { if (ApplyBlockStats(d, 24f, 160f, 14f)) changed = true; }
                else if (id.Contains("upgrade_") && (d.FootprintShape != BlockFootprintShape.Box || d.Dimensions != Vector3Int.one)) { /* Large non-box upgrades keep their custom stats */ }
                else if (id.Contains("reactor")) { if (ApplyBlockStats(d, 22f, 140f, 6f)) changed = true; }
                else if (id == "shield_dreadnought_2x2x2") { if (ApplyBlockStats(d, 160f, 950f, 16f)) changed = true; }
                else if (id == "shield_titan_3x3x3") { if (ApplyBlockStats(d, 480f, 2600f, 22f)) changed = true; }
                else if (id == "shield_citadel_4x4x4") { if (ApplyBlockStats(d, 1150f, 6200f, 28f)) changed = true; }
                else if (id.Contains("shield_hub")) { if (ApplyBlockStats(d, 14f, 130f, 10f)) changed = true; }
                else if (id.Contains("upgrade_shield")) { if (ApplyBlockStats(d, 18f, 105f, 8f)) changed = true; }
                else if (id.Contains("shield"))
                {
                    if (ApplyBlockStats(d, 20f, 160f, 8f)) changed = true;
                    if (d.ShieldCapacity < 450f) { d.ShieldCapacity = 480f; EditorUtility.SetDirty(d); changed = true; }
                }
                else if (id == "cargo_hold_2x2x2") { if (ApplyBlockStats(d, 95f, 420f, 6f)) changed = true; }
                else if (id == "cargo_hold_large_3x2x4") { if (ApplyBlockStats(d, 240f, 1050f, 8f)) changed = true; }
                else if (id == "cargo_hold_capital_4x3x6") { if (ApplyBlockStats(d, 640f, 2800f, 10f)) changed = true; }
                else if (id == "cargo_conveyor_1x1x1") { if (ApplyBlockStats(d, 6f, 45f, 2f)) changed = true; }
                else if (id == "cargo_bay_exterior_2x2x2") { if (ApplyBlockStats(d, 110f, 680f, 14f)) changed = true; }
                else if (id == "cargo_bay_capital_3x2x3") { if (ApplyBlockStats(d, 260f, 1650f, 18f)) changed = true; }
                else if (id.Contains("conveyor") || id.Contains("fuel_pipe")) { if (ApplyBlockStats(d, 5f, 45f, 2f)) changed = true; }
                else if (id == "fuel_depot_large_2x2x2") { if (ApplyBlockStats(d, 140f, 680f, 12f)) changed = true; }
                else if (id.Contains("fuel_depot")) { if (ApplyBlockStats(d, 20f, 120f, 6f)) changed = true; }
                else if (id.Contains("ammo_depot") || id.Contains("rocket_depot")) { if (ApplyBlockStats(d, 18f, 110f, 4f)) changed = true; }
                else if (id.Contains("power_conduit")) { if (ApplyBlockStats(d, 18f, 180f, 10f)) changed = true; }
                else if (id.Contains("energy_hub")) { if (ApplyBlockStats(d, 14f, 130f, 10f)) changed = true; }
                else if (id.Contains("upgrade_energy")) { if (ApplyBlockStats(d, 16f, 105f, 6f)) changed = true; }
                else if (id.Contains("gyro_small")) { if (ApplyBlockStats(d, 20f, 160f, 10f)) changed = true; }
                else if (id.Contains("gyro_heavy")) { if (ApplyBlockStats(d, 150f, 900f, 16f)) changed = true; }
                else if (id.Contains("thruster_hub")) { if (ApplyBlockStats(d, 16f, 135f, 10f)) changed = true; }
                else if (id.Contains("upgrade_thruster")) { if (ApplyBlockStats(d, 19f, 112f, 9f)) changed = true; }
                else if (id == "engine_medium_1x1x3")
                {
                    if (ApplyBlockStats(d, 42f, 320f, 12f)) changed = true;
                    if (Mathf.Abs(d.ThrusterRampUpSeconds - 1.6f) > 0.05f) { d.ThrusterRampUpSeconds = 1.6f; EditorUtility.SetDirty(d); changed = true; }
                }
                else if (id == "engine_heavy_2x2x4")
                {
                    if (ApplyBlockStats(d, 210f, 1350f, 18f)) changed = true;
                    if (Mathf.Abs(d.ThrusterRampUpSeconds - 3.2f) > 0.05f) { d.ThrusterRampUpSeconds = 3.2f; EditorUtility.SetDirty(d); changed = true; }
                }
                else if (id == "engine_super_dreadnought_9x9x18")
                {
                    if (ApplyBlockStats(d, 4200f, 22000f, 34f)) changed = true;
                    if (Mathf.Abs(d.ThrusterRampUpSeconds - 6.8f) > 0.05f) { d.ThrusterRampUpSeconds = 6.8f; EditorUtility.SetDirty(d); changed = true; }
                }
                else if (id == "engine_executor_11x11x22")
                {
                    if (ApplyBlockStats(d, 7400f, 38000f, 38f)) changed = true;
                    if (Mathf.Abs(d.ThrusterRampUpSeconds - 8.5f) > 0.05f) { d.ThrusterRampUpSeconds = 8.5f; EditorUtility.SetDirty(d); changed = true; }
                }
                else if (id == "engine_capital_3x3x9")
                {
                    if (ApplyBlockStats(d, 980f, 4800f, 26f)) changed = true;
                    if (Mathf.Abs(d.ThrusterRampUpSeconds - 6.0f) > 0.05f) { d.ThrusterRampUpSeconds = 6.0f; EditorUtility.SetDirty(d); changed = true; }
                }
                else if (id == "engine_leviathan_5x5x12")
                {
                    if (ApplyBlockStats(d, 2800f, 14500f, 34f)) changed = true;
                    if (Mathf.Abs(d.ThrusterRampUpSeconds - 9.5f) > 0.05f) { d.ThrusterRampUpSeconds = 9.5f; EditorUtility.SetDirty(d); changed = true; }
                }
                else if (id.Contains("engine"))
                {
                    if (ApplyBlockStats(d, 24f, 200f, 10f)) changed = true;
                    if (d.ThrusterRampUpSeconds <= 0.01f) { d.ThrusterRampUpSeconds = 0.65f; EditorUtility.SetDirty(d); changed = true; }
                }

                // Weapons: size-consistent mass/HP/armor + moderated BaseDamage & AP for tactical capital ship battles!
                else if (id.Contains("flak"))
                {
                    if (ApplyBlockStats(d, 16f, 180f, 10f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 10f, 4f, 0f)) changed = true;
                }
                else if (id.Contains("ion"))
                {
                    if (ApplyBlockStats(d, 22f, 210f, 12f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 34f, 6f, 0f)) changed = true;
                }
                else if (id == "turret_heavy_laser_2x3x2")
                {
                    if (ApplyBlockStats(d, 140f, 1100f, 18f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 95f, 28f, 2.8f)) changed = true;
                }
                else if (id.Contains("turret_laser"))
                {
                    if (ApplyBlockStats(d, 24f, 220f, 12f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 20f, 10f, 0.8f)) changed = true;
                }
                else if (id == "turret_heavy_missile_2x2x2")
                {
                    if (ApplyBlockStats(d, 135f, 980f, 18f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 135f, 36f, 4.2f)) changed = true;
                }
                else if (id.Contains("launcher") || id.Contains("missile"))
                {
                    if (ApplyBlockStats(d, 26f, 230f, 12f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 65f, 16f, 1.8f)) changed = true;
                }
                else if (id == "turret_dreadnought_railgun_5x4x5")
                {
                    if (ApplyBlockStats(d, 1650f, 9500f, 36f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 1150f, 78f, 11f)) changed = true;
                }
                else if (id == "laser_spinal_nova_3x3x8")
                {
                    if (ApplyBlockStats(d, 1400f, 7800f, 32f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 2400f, 95f, 14f)) changed = true;
                }
                else if (id.Contains("capital_cannon"))
                {
                    if (ApplyBlockStats(d, 290f, 2400f, 28f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 340f, 44f, 5.5f)) changed = true;
                }
                else if (id.Contains("artillery"))
                {
                    if (ApplyBlockStats(d, 30f, 280f, 16f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 92f, 24f, 2.6f)) changed = true;
                }
                else if (id.Contains("laser_array_small"))
                {
                    if (ApplyBlockStats(d, 24f, 260f, 14f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 88f, 22f, 1.8f)) changed = true;
                }
                else if (id.Contains("laser_array_large"))
                {
                    if (ApplyBlockStats(d, 175f, 1450f, 24f)) changed = true;
                    if (ApplyWeaponCombat(d.WeaponDefinition, 310f, 38f, 4.2f)) changed = true;
                }

                // Ensure every percentage-based upgrade module carries an explicit flat-gain cap
                if (!d.IsMultistructureHub && d.UpgradeTarget != BlockUpgradeTarget.None && d.UpgradeMaxFlatGain <= 0.001f)
                {
                    float defaultCap = WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(d);
                    if (defaultCap > 0.001f)
                    {
                        d.UpgradeMaxFlatGain = defaultCap;
                        EditorUtility.SetDirty(d);
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private static bool EnsureInCatalogList(SerializedProperty listProp, BlockDefinitionSO target)
        {
            if (target == null) return false;
            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (listProp.GetArrayElementAtIndex(i).objectReferenceValue == target)
                    return false;
            }
            int idx = listProp.arraySize;
            listProp.InsertArrayElementAtIndex(idx);
            listProp.GetArrayElementAtIndex(idx).objectReferenceValue = target;
            return true;
        }

        public static void GenerateAndAssignAll(bool forceRegenerate)
        {
            EnsureFolder(TexturesFolder);
            EnsureFolder(MaterialsFolder);

            string[] blockGuids = AssetDatabase.FindAssets("t:BlockDefinitionSO", new[] { "Assets/_Project/Data" });
            if (blockGuids.Length == 0)
            {
                Debug.LogWarning("[BlockTextureGenerator] No BlockDefinitionSO assets found under Assets/_Project/Data.");
                return;
            }

            int generatedCount = 0;
            try
            {
                for (int i = 0; i < blockGuids.Length; i++)
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(blockGuids[i]);
                    var def = AssetDatabase.LoadAssetAtPath<BlockDefinitionSO>(assetPath);
                    if (def == null) continue;

                    VisualProfile profile = ResolveVisualProfile(def);
                    string key = profile.ToString();

                    EditorUtility.DisplayProgressBar(
                        "Generating Block PBR Textures",
                        $"Processing {def.BlockId} ({key})...",
                        (float)i / blockGuids.Length
                    );

                    Material mat = GetOrCreateProfileMaterial(profile, key, forceRegenerate);
                    if (mat != null && def.Material != mat)
                    {
                        def.Material = mat;
                        EditorUtility.SetDirty(def);
                        generatedCount++;
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[BlockTextureGenerator] Generated/verified PBR textures and assigned materials to {blockGuids.Length} block definitions ({generatedCount} updated).");
        }

        private static VisualProfile ResolveVisualProfile(BlockDefinitionSO def)
        {
            string id = (def.BlockId ?? def.name ?? string.Empty).ToLowerInvariant();

            if (id.Contains("slope") || def.Category == BlockCategory.Slope) return VisualProfile.Slope;
            if (id.Contains("bridge")) return VisualProfile.CommandBridge;
            if (id.Contains("cockpit") || def.Category == BlockCategory.Cockpit) return VisualProfile.Cockpit;
            if (id.Contains("conduit") || def.Category == BlockCategory.PowerConduit) return VisualProfile.PowerConduit;
            if (id.Contains("gyro") || def.GyroTorque > 0f) return VisualProfile.Gyroscope;
            if (id.Contains("thruster_hub")) return VisualProfile.ThrusterHub;
            if (id.Contains("upgrade_thruster_boost")) return VisualProfile.ThrusterUpgradeBoost;
            if (id.Contains("upgrade_thruster_ramp")) return VisualProfile.ThrusterUpgradeRamp;
            if (id.Contains("upgrade_thruster_efficiency")) return VisualProfile.ThrusterUpgradeEfficiency;
            if (id.Contains("upgrade_thruster_vector")) return VisualProfile.ThrusterUpgradeVector;
            if (id.Contains("engine") || id.Contains("thruster") || def.Category == BlockCategory.Engine) return VisualProfile.Engine;
            if (id.Contains("reactor_hub")) return VisualProfile.EnergyHub;
            if (id.Contains("upgrade_reactor_output")) return VisualProfile.EnergyUpgradeDamage;
            if (id.Contains("upgrade_reactor_cooling")) return VisualProfile.ThrusterUpgradeEfficiency;
            if (id.Contains("upgrade_reactor_containment")) return VisualProfile.ShieldUpgradeResist;
            if (id.Contains("reactor") || def.Category == BlockCategory.Reactor) return VisualProfile.Reactor;
            if (id.Contains("shield_hub")) return VisualProfile.ShieldHub;
            if (id.Contains("upgrade_shield_capacity")) return VisualProfile.ShieldUpgradeCap;
            if (id.Contains("upgrade_shield_regen")) return VisualProfile.ShieldUpgradeRegen;
            if (id.Contains("upgrade_shield_resist")) return VisualProfile.ShieldUpgradeResist;
            if (id.Contains("upgrade_shield_reboot")) return VisualProfile.ShieldUpgradeReboot;
            if (id.Contains("cargo_bay") || def.IsCargoBay) return VisualProfile.EnergyHub;
            if (id.Contains("cargo_conveyor")) return VisualProfile.AmmoConveyor;
            if (id.Contains("cargo_hold")) return VisualProfile.AmmoDepot;
            if (id.Contains("fuel_pipe")) return VisualProfile.AmmoConveyor;
            if (id.Contains("fuel_depot")) return VisualProfile.AmmoDepot;
            if (id.Contains("dreadnought_railgun")) return VisualProfile.TurretArtillery;
            if (id.Contains("spinal_nova")) return VisualProfile.FixedLaserArray;
            if (id.Contains("heavy_laser")) return VisualProfile.TurretLaser;
            if (id.Contains("heavy_missile")) return VisualProfile.TurretMissile;
            if (id.Contains("shield") || def.Category == BlockCategory.Shield) return VisualProfile.Shield;
            if (id.Contains("rocket") && id.Contains("conveyor")) return VisualProfile.RocketConveyor;
            if (id.Contains("rocket") && id.Contains("depot")) return VisualProfile.RocketDepot;
            if (id.Contains("ammo") && id.Contains("conveyor")) return VisualProfile.AmmoConveyor;
            if (id.Contains("energy_hub") || def.IsMultistructureHub) return VisualProfile.EnergyHub;
            if (id.Contains("upgrade_energy_range")) return VisualProfile.EnergyUpgradeRange;
            if (id.Contains("upgrade_energy_firerate")) return VisualProfile.EnergyUpgradeFireRate;
            if (id.Contains("upgrade_energy_damage")) return VisualProfile.EnergyUpgradeDamage;
            if (id.Contains("upgrade_energy_pen")) return VisualProfile.EnergyUpgradePen;
            if (id.Contains("ammo") || id.Contains("depot") || def.Category == BlockCategory.AmmoDepot) return VisualProfile.AmmoDepot;

            if (id.Contains("turret") || def.Category == BlockCategory.Weapon)
            {
                if (id.Contains("laser_array") || (def.WeaponDefinition != null && def.WeaponDefinition.IsFixedArc))
                    return VisualProfile.FixedLaserArray;

                if (def.WeaponDefinition != null)
                {
                    return def.WeaponDefinition.Archetype switch
                    {
                        WeaponArchetype.IonEmpCannon => VisualProfile.TurretIon,
                        WeaponArchetype.FlakPointDefense => VisualProfile.TurretFlak,
                        WeaponArchetype.MissileTorpedo => VisualProfile.TurretMissile,
                        WeaponArchetype.LaserCannon => VisualProfile.TurretLaser,
                        _ => VisualProfile.TurretArtillery
                    };
                }

                if (id.Contains("laser")) return VisualProfile.TurretLaser;
                if (id.Contains("ion") || id.Contains("emp")) return VisualProfile.TurretIon;
                if (id.Contains("flak") || id.Contains("pd")) return VisualProfile.TurretFlak;
                if (id.Contains("missile") || id.Contains("launcher") || id.Contains("torpedo")) return VisualProfile.TurretMissile;
                return VisualProfile.TurretArtillery;
            }

            return VisualProfile.Hull;
        }

        private static Material GetOrCreateProfileMaterial(VisualProfile profile, string key, bool forceRegenerate)
        {
            string matPath = $"{MaterialsFolder}/Mat_{key}.mat";
            string albedoPath = $"{TexturesFolder}/Tex_{key}_Albedo.png";
            string normalPath = $"{TexturesFolder}/Tex_{key}_Normal.png";
            string maskPath = $"{TexturesFolder}/Tex_{key}_Mask.png";
            string emissionPath = $"{TexturesFolder}/Tex_{key}_Emission.png";

            bool hasEmission = profile != VisualProfile.Hull && profile != VisualProfile.Slope;

            bool needTextures = forceRegenerate
                                || !File.Exists(albedoPath)
                                || !File.Exists(normalPath)
                                || !File.Exists(maskPath)
                                || (hasEmission && !File.Exists(emissionPath));

            if (needTextures)
            {
                var canvas = new PbrCanvas(TexSize);
                PaintProfile(canvas, profile);

                WritePng(albedoPath, canvas.BuildAlbedoTexture());
                WritePng(normalPath, canvas.BuildNormalTexture(strength: 4.5f));
                WritePng(maskPath, canvas.BuildMaskTexture());
                if (hasEmission)
                {
                    WritePng(emissionPath, canvas.BuildEmissionTexture());
                }

                AssetDatabase.ImportAsset(albedoPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(normalPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(maskPath, ImportAssetOptions.ForceUpdate);
                if (hasEmission)
                    AssetDatabase.ImportAsset(emissionPath, ImportAssetOptions.ForceUpdate);

                ConfigureImporter(albedoPath, isNormal: false, isSrgb: true);
                ConfigureImporter(normalPath, isNormal: true, isSrgb: false);
                ConfigureImporter(maskPath, isNormal: false, isSrgb: false);
                if (hasEmission)
                    ConfigureImporter(emissionPath, isNormal: false, isSrgb: true);
            }

            Texture2D albedoTex = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
            Texture2D normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            Texture2D maskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
            Texture2D emissionTex = hasEmission ? AssetDatabase.LoadAssetAtPath<Texture2D>(emissionPath) : null;

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Lit")
                            ?? Shader.Find("Universal Render Pipeline/Lit");

            if (mat == null)
            {
                mat = new Material(shader) { name = $"Mat_{key}" };
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            // Configure opaque URP Particles/Lit so BOTH MaterialPropertyBlock (_BaseColor in Editor)
            // AND baked MeshBaker vertex colors (in Combat) multiply cleanly with PBR maps.
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_ColorMode", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.One);
            mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
            mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);
            mat.SetFloat("_ZWrite", 1f);
            mat.SetFloat("_Cull", (float)CullMode.Back);
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.DisableKeyword("_ALPHAMODULATE_ON");
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = (int)RenderQueue.Geometry;

            mat.SetTexture("_BaseMap", albedoTex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetColor("_Color", Color.white);

            if (maskTex != null)
            {
                mat.SetTexture("_MetallicGlossMap", maskTex);
                mat.SetFloat("_Metallic", 1f);
                mat.SetFloat("_Smoothness", 1f);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }

            if (normalTex != null)
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetFloat("_BumpScale", 1.15f);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (emissionTex != null)
            {
                float hdrBoost = profile switch
                {
                    VisualProfile.Reactor => 2.1f,
                    VisualProfile.Engine => 2.2f,
                    VisualProfile.Shield => 2.0f,
                    VisualProfile.Cockpit => 1.75f,
                    _ => 1.55f
                };
                mat.SetTexture("_EmissionMap", emissionTex);
                mat.SetColor("_EmissionColor", new Color(hdrBoost, hdrBoost, hdrBoost, 1f));
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission;
            }
            else
            {
                mat.SetTexture("_EmissionMap", null);
                mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        // =========================================================================
        // PROFILE PAINTERS
        // =========================================================================

        private static void PaintProfile(PbrCanvas c, VisualProfile profile)
        {
            switch (profile)
            {
                case VisualProfile.Hull:
                    PaintHullFull(c.Full());
                    break;
                case VisualProfile.Slope:
                    PaintSlopeFull(c.Full());
                    break;
                case VisualProfile.Cockpit:
                    PaintCockpitAtlas(c);
                    break;
                case VisualProfile.CommandBridge:
                    PaintCommandBridgeAtlas(c);
                    break;
                case VisualProfile.Engine:
                    PaintEngineAtlas(c);
                    break;
                case VisualProfile.Reactor:
                    PaintReactorAtlas(c);
                    break;
                case VisualProfile.Shield:
                    PaintShieldAtlas(c);
                    break;
                case VisualProfile.AmmoDepot:
                    PaintAmmoDepotAtlas(c);
                    break;
                case VisualProfile.AmmoConveyor:
                    PaintConveyorAtlas(c, new Color(0.92f, 0.74f, 0.24f), new Color(0.96f, 0.72f, 0.16f));
                    break;
                case VisualProfile.RocketDepot:
                    PaintRocketDepotAtlas(c);
                    break;
                case VisualProfile.RocketConveyor:
                    PaintConveyorAtlas(c, new Color(0.94f, 0.24f, 0.20f), new Color(1.0f, 0.36f, 0.22f));
                    break;
                case VisualProfile.EnergyHub:
                    PaintEnergyHubAtlas(c);
                    break;
                case VisualProfile.EnergyUpgradeRange:
                    PaintEnergyUpgradeAtlas(c, new Color(0.18f, 0.88f, 1.0f), 1);
                    break;
                case VisualProfile.EnergyUpgradeFireRate:
                    PaintEnergyUpgradeAtlas(c, new Color(1.0f, 0.88f, 0.16f), 2);
                    break;
                case VisualProfile.EnergyUpgradeDamage:
                    PaintEnergyUpgradeAtlas(c, new Color(0.88f, 0.26f, 1.0f), 3);
                    break;
                case VisualProfile.EnergyUpgradePen:
                    PaintEnergyUpgradeAtlas(c, new Color(1.0f, 0.48f, 0.14f), 4);
                    break;
                case VisualProfile.PowerConduit:
                    PaintPowerConduitAtlas(c);
                    break;
                case VisualProfile.TurretArtillery:
                    PaintTurretAtlas(c, new Color(0.95f, 0.58f, 0.14f), TurretStyle.Artillery);
                    break;
                case VisualProfile.TurretIon:
                    PaintTurretAtlas(c, new Color(0.18f, 0.88f, 1.0f), TurretStyle.Ion);
                    break;
                case VisualProfile.TurretFlak:
                    PaintTurretAtlas(c, new Color(0.55f, 0.96f, 0.25f), TurretStyle.Flak);
                    break;
                case VisualProfile.TurretMissile:
                    PaintTurretAtlas(c, new Color(0.96f, 0.24f, 0.20f), TurretStyle.Missile);
                    break;
                case VisualProfile.TurretLaser:
                    PaintTurretAtlas(c, new Color(0.24f, 0.78f, 1.0f), TurretStyle.Laser);
                    break;
                case VisualProfile.FixedLaserArray:
                    PaintTurretAtlas(c, new Color(0.18f, 0.90f, 1.0f), TurretStyle.FixedLaser);
                    break;
                case VisualProfile.Gyroscope:
                    PaintGyroscopeAtlas(c);
                    break;
                case VisualProfile.ShieldHub:
                    PaintEnergyHubAtlas(c);
                    break;
                case VisualProfile.ShieldUpgradeCap:
                    PaintEnergyUpgradeAtlas(c, new Color(0.16f, 0.72f, 1.0f), 1);
                    break;
                case VisualProfile.ShieldUpgradeRegen:
                    PaintEnergyUpgradeAtlas(c, new Color(0.16f, 0.96f, 0.72f), 2);
                    break;
                case VisualProfile.ShieldUpgradeResist:
                    PaintEnergyUpgradeAtlas(c, new Color(0.42f, 0.48f, 1.0f), 3);
                    break;
                case VisualProfile.ShieldUpgradeReboot:
                    PaintEnergyUpgradeAtlas(c, new Color(0.24f, 0.96f, 1.0f), 4);
                    break;
                case VisualProfile.ThrusterHub:
                    PaintEnergyHubAtlas(c);
                    break;
                case VisualProfile.ThrusterUpgradeBoost:
                    PaintEnergyUpgradeAtlas(c, new Color(1.0f, 0.45f, 0.12f), 1);
                    break;
                case VisualProfile.ThrusterUpgradeRamp:
                    PaintEnergyUpgradeAtlas(c, new Color(1.0f, 0.82f, 0.18f), 2);
                    break;
                case VisualProfile.ThrusterUpgradeEfficiency:
                    PaintEnergyUpgradeAtlas(c, new Color(0.28f, 0.94f, 0.58f), 3);
                    break;
                case VisualProfile.ThrusterUpgradeVector:
                    PaintEnergyUpgradeAtlas(c, new Color(1.0f, 0.62f, 0.28f), 4);
                    break;
            }
        }

        // --- 1. HULL ARMOR PLATING (Full 512x512 seamless tile) ---
        private static void PaintHullFull(SubCanvas s)
        {
            s.FillBasePlate(0.86f, 0.52f, 0.44f, grainStrength: 0.045f, seed: 11);

            // Outer recessed border groove
            s.DrawBeveledPanel(0.03f, 0.03f, 0.94f, 0.94f, 0.88f, 0.56f, 0.48f, heightOffset: 0.14f, bevel: 0.025f);

            // Asymmetric sci-fi sub-panels
            s.DrawSeamLineH(0.58f, 0.04f, 0.96f, 0.014f);
            s.DrawSeamLineV(0.38f, 0.04f, 0.58f, 0.014f);
            s.DrawSeamLineV(0.68f, 0.58f, 0.96f, 0.014f);

            // Slightly darker reinforced inspection hatch in lower-right panel
            s.DrawBeveledPanel(0.43f, 0.09f, 0.48f, 0.43f, 0.80f, 0.62f, 0.52f, heightOffset: 0.08f, bevel: 0.018f);
            s.DrawLouvers(0.49f, 0.15f, 0.36f, 0.13f, count: 4, horizontal: true);

            // Subtle upper technical rib
            s.DrawBeveledPanel(0.09f, 0.65f, 0.53f, 0.24f, 0.91f, 0.50f, 0.42f, heightOffset: 0.06f, bevel: 0.015f);

            // Corner bolts & panel rivets
            float[] rx = { 0.07f, 0.34f, 0.42f, 0.93f };
            float[] ry = { 0.07f, 0.54f, 0.62f, 0.93f };
            foreach (float x in rx)
                foreach (float y in ry)
                    s.DrawRivet(x, y, 0.013f);
        }

        // --- 2. SLOPED REACTIVE ARMOR (Full 512x512 tile) ---
        private static void PaintSlopeFull(SubCanvas s)
        {
            s.FillBasePlate(0.90f, 0.66f, 0.56f, grainStrength: 0.04f, seed: 29);

            // Heavy longitudinal reactive armor ribs
            s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.42f, 0.92f, 0.70f, 0.58f, heightOffset: 0.18f, bevel: 0.03f);
            s.DrawBeveledPanel(0.04f, 0.52f, 0.92f, 0.44f, 0.87f, 0.65f, 0.54f, heightOffset: 0.18f, bevel: 0.03f);

            // Diagonal reinforced stress seams (gives unmistakable sloped armor identity)
            s.DrawDiagonalSeam(0.18f, 0.05f, 0.36f, 0.45f, 0.014f);
            s.DrawDiagonalSeam(0.82f, 0.05f, 0.64f, 0.45f, 0.014f);
            s.DrawDiagonalSeam(0.18f, 0.53f, 0.36f, 0.95f, 0.014f);
            s.DrawDiagonalSeam(0.82f, 0.53f, 0.64f, 0.95f, 0.014f);

            // Subtle directional armor chevron in center
            s.DrawRect(0.42f, 0.475f, 0.16f, 0.03f, new Color(0.60f, 0.64f, 0.68f), 0.75f, 0.60f, -0.08f);

            // Heavy armor bolts
            float[] bx = { 0.09f, 0.50f, 0.91f };
            float[] by = { 0.10f, 0.40f, 0.58f, 0.90f };
            foreach (float x in bx)
                foreach (float y in by)
                    s.DrawRivet(x, y, 0.016f);
        }

        // --- 3. COMMAND BRIDGE / COCKPIT (2x2 Directional Atlas) ---
        private static void PaintCockpitAtlas(PbrCanvas c)
        {
            Color bridgeCyan = new Color(0.20f, 0.84f, 1.0f);
            Color bridgeGlassDark = new Color(0.12f, 0.30f, 0.44f);

            // FRONT (+Z): Iconic armored multi-pane bridge visor
            SubCanvas front = c.QFront();
            front.FillBasePlate(0.86f, 0.58f, 0.50f, 0.035f, 31);
            front.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.88f, 0.60f, 0.52f, 0.14f, 0.03f);

            // Outer recessed visor surround
            front.DrawRect(0.10f, 0.34f, 0.80f, 0.44f, new Color(0.24f, 0.27f, 0.32f), 0.72f, 0.42f, -0.18f);
            // Glowing armored bridge glass panes (3-pane starship window)
            front.DrawEmissiveWindow(0.14f, 0.40f, 0.20f, 0.32f, bridgeGlassDark, bridgeCyan * 0.85f);
            front.DrawEmissiveWindow(0.37f, 0.38f, 0.26f, 0.36f, bridgeGlassDark, bridgeCyan);
            front.DrawEmissiveWindow(0.66f, 0.40f, 0.20f, 0.32f, bridgeGlassDark, bridgeCyan * 0.85f);

            // Lower armored chin grille + Port (Red) / Starboard (Green) navigation beacons
            front.DrawLouvers(0.26f, 0.12f, 0.48f, 0.14f, 4, horizontal: true);
            front.DrawEmissiveLed(0.14f, 0.19f, 0.035f, new Color(1.0f, 0.20f, 0.18f)); // Port Red
            front.DrawEmissiveLed(0.86f, 0.19f, 0.035f, new Color(0.18f, 1.0f, 0.38f)); // Starboard Green

            // TOP (+Y): Command cupola sensor dish & status lights
            SubCanvas top = c.QTop();
            top.FillBasePlate(0.86f, 0.58f, 0.50f, 0.035f, 32);
            top.DrawBeveledPanel(0.05f, 0.05f, 0.90f, 0.90f, 0.88f, 0.58f, 0.50f, 0.12f, 0.03f);
            top.DrawRing(0.50f, 0.46f, 0.28f, 0.22f, new Color(0.45f, 0.48f, 0.54f), 0.75f, 0.60f, 0.16f);
            top.DrawCircle(0.50f, 0.46f, 0.20f, new Color(0.32f, 0.38f, 0.46f), 0.70f, 0.72f, 0.22f);
            top.DrawEmissiveCircle(0.50f, 0.46f, 0.09f, bridgeCyan * 0.9f);
            // Forward chevron strip near top (+Z)
            top.DrawEmissiveRect(0.24f, 0.82f, 0.52f, 0.06f, bridgeCyan * 0.8f);

            // BACK (-Z): Armored airlock bulkhead hatch
            SubCanvas back = c.QBack();
            back.FillBasePlate(0.82f, 0.56f, 0.45f, 0.04f, 33);
            back.DrawBeveledPanel(0.05f, 0.05f, 0.90f, 0.90f, 0.84f, 0.56f, 0.46f, 0.12f, 0.03f);
            back.DrawBeveledPanel(0.24f, 0.14f, 0.52f, 0.72f, 0.70f, 0.62f, 0.48f, -0.06f, 0.025f);
            back.DrawRing(0.50f, 0.50f, 0.15f, 0.10f, new Color(0.82f, 0.84f, 0.86f), 0.82f, 0.68f, 0.15f);
            back.DrawEmissiveLed(0.15f, 0.82f, 0.03f, new Color(1.0f, 0.72f, 0.15f));

            // SIDES & BOTTOM: Reinforced bridge armor with side viewport slits
            SubCanvas side = c.QSide();
            side.FillBasePlate(0.86f, 0.58f, 0.50f, 0.035f, 34);
            side.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.88f, 0.58f, 0.50f, 0.12f, 0.03f);
            side.DrawSeamLineH(0.42f, 0.06f, 0.94f, 0.016f);
            // Side observation slit angled toward front (u -> 1 is front)
            side.DrawRect(0.42f, 0.54f, 0.48f, 0.24f, new Color(0.24f, 0.28f, 0.34f), 0.70f, 0.45f, -0.14f);
            side.DrawEmissiveWindow(0.46f, 0.58f, 0.40f, 0.16f, bridgeGlassDark, bridgeCyan * 0.85f);
            side.DrawLouvers(0.12f, 0.14f, 0.34f, 0.20f, 4, horizontal: false);
            side.DrawCornerRivets(0.09f);
        }

        // --- 3B. HEAVY COMMAND BRIDGE 2x1x2 (2x2 Directional Atlas) ---
        private static void PaintCommandBridgeAtlas(PbrCanvas c)
        {
            Color holoCyan = new Color(0.18f, 0.90f, 1.0f);
            Color goldTrim = new Color(0.95f, 0.78f, 0.28f);
            Color bridgeGlass = new Color(0.10f, 0.28f, 0.42f);

            // FRONT (+Z): Wide panoramic 5-pane capital ship command deck viewport
            SubCanvas front = c.QFront();
            front.FillBasePlate(0.88f, 0.62f, 0.54f, 0.03f, 35);
            front.DrawBeveledPanel(0.03f, 0.03f, 0.94f, 0.94f, 0.90f, 0.64f, 0.54f, 0.16f, 0.025f);
            front.DrawRect(0.08f, 0.80f, 0.84f, 0.07f, goldTrim, 0.82f, 0.66f, 0.08f);
            front.DrawRect(0.07f, 0.34f, 0.86f, 0.42f, new Color(0.20f, 0.24f, 0.30f), 0.74f, 0.44f, -0.18f);
            for (int k = 0; k < 5; k++)
            {
                float wx = 0.10f + k * 0.162f;
                front.DrawEmissiveWindow(wx, 0.38f, 0.135f, 0.34f, bridgeGlass, holoCyan * (k == 2 ? 1.1f : 0.85f));
            }
            front.DrawLouvers(0.22f, 0.12f, 0.56f, 0.14f, 5, horizontal: true);
            front.DrawEmissiveLed(0.11f, 0.19f, 0.032f, new Color(1.0f, 0.22f, 0.18f));
            front.DrawEmissiveLed(0.89f, 0.19f, 0.032f, new Color(0.18f, 1.0f, 0.40f));

            // TOP (+Y): Dual Star-Destroyer style command sensor domes + tactical holo strip
            SubCanvas top = c.QTop();
            top.FillBasePlate(0.88f, 0.62f, 0.52f, 0.03f, 36);
            top.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.90f, 0.62f, 0.52f, 0.14f, 0.03f);
            top.DrawRing(0.30f, 0.50f, 0.20f, 0.15f, goldTrim, 0.84f, 0.68f, 0.16f);
            top.DrawEmissiveCircle(0.30f, 0.50f, 0.11f, holoCyan);
            top.DrawRing(0.70f, 0.50f, 0.20f, 0.15f, goldTrim, 0.84f, 0.68f, 0.16f);
            top.DrawEmissiveCircle(0.70f, 0.50f, 0.11f, holoCyan);
            top.DrawEmissiveRect(0.20f, 0.82f, 0.60f, 0.06f, holoCyan * 0.9f);
            top.DrawCornerRivets(0.08f);

            // BACK (-Z): Reinforced command bulkhead
            SubCanvas back = c.QBack();
            back.FillBasePlate(0.84f, 0.60f, 0.48f, 0.035f, 37);
            back.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.86f, 0.60f, 0.48f, 0.14f, 0.03f);
            back.DrawBeveledPanel(0.20f, 0.14f, 0.60f, 0.72f, 0.72f, 0.64f, 0.50f, -0.06f, 0.025f);
            back.DrawEmissiveRect(0.30f, 0.76f, 0.40f, 0.05f, goldTrim);

            // SIDES & BOTTOM: Armored command gallery windows
            SubCanvas side = c.QSide();
            side.FillBasePlate(0.88f, 0.62f, 0.52f, 0.03f, 38);
            side.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.90f, 0.62f, 0.52f, 0.14f, 0.03f);
            side.DrawRect(0.10f, 0.78f, 0.80f, 0.08f, goldTrim, 0.82f, 0.65f, 0.08f);
            side.DrawRect(0.16f, 0.44f, 0.72f, 0.24f, new Color(0.22f, 0.26f, 0.32f), 0.72f, 0.45f, -0.14f);
            for (int k = 0; k < 3; k++)
            {
                side.DrawEmissiveWindow(0.20f + k * 0.22f, 0.48f, 0.18f, 0.16f, bridgeGlass, holoCyan * 0.85f);
            }
            side.DrawLouvers(0.16f, 0.14f, 0.68f, 0.20f, 6, horizontal: false);
            side.DrawCornerRivets(0.08f);
        }

        // --- 7B. HEAVY 1x1x1 POWER CONDUIT BUS (2x2 Directional Atlas) ---
        private static void PaintPowerConduitAtlas(PbrCanvas c)
        {
            Color busCyan = new Color(0.28f, 0.94f, 1.0f);
            Color copperBus = new Color(0.92f, 0.58f, 0.22f);

            void PaintConduitFace(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.76f, 0.72f, 0.54f, 0.04f, seed);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.78f, 0.72f, 0.54f, 0.12f, 0.03f);
                // Cross-shaped recessed power channels running to all 4 edges (visually connects adjacent conduits!)
                s.DrawRect(0.36f, 0.04f, 0.28f, 0.92f, new Color(0.18f, 0.22f, 0.28f), 0.76f, 0.48f, -0.20f);
                s.DrawRect(0.04f, 0.36f, 0.92f, 0.28f, new Color(0.18f, 0.22f, 0.28f), 0.76f, 0.48f, -0.20f);
                // Copper insulating collars
                s.DrawRect(0.32f, 0.14f, 0.36f, 0.07f, copperBus, 0.88f, 0.68f, 0.10f);
                s.DrawRect(0.32f, 0.79f, 0.36f, 0.07f, copperBus, 0.88f, 0.68f, 0.10f);
                s.DrawRect(0.14f, 0.32f, 0.07f, 0.36f, copperBus, 0.88f, 0.68f, 0.10f);
                s.DrawRect(0.79f, 0.32f, 0.07f, 0.36f, copperBus, 0.88f, 0.68f, 0.10f);
                // Bright glowing 600 MW plasma energy cross-bus
                s.DrawEmissiveRect(0.43f, 0.05f, 0.14f, 0.90f, busCyan);
                s.DrawEmissiveRect(0.05f, 0.43f, 0.90f, 0.14f, busCyan);
                s.DrawRing(0.50f, 0.50f, 0.20f, 0.14f, copperBus, 0.88f, 0.72f, 0.16f);
                s.DrawEmissiveCircle(0.50f, 0.50f, 0.12f, new Color(0.75f, 0.98f, 1.0f));
                s.DrawCornerRivets(0.10f);
            }

            PaintConduitFace(c.QFront(), 75);
            PaintConduitFace(c.QBack(), 76);
            PaintConduitFace(c.QTop(), 77);
            PaintConduitFace(c.QSide(), 78);
        }

        // --- 7C. SHELL & ROCKET CONVEYOR FEEDERS ---
        private static void PaintConveyorAtlas(PbrCanvas c, Color stripeCol, Color ledCol)
        {
            void PaintFace(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.66f, 0.54f, 0.40f, 0.045f, seed);
                s.DrawBeveledPanel(0.05f, 0.05f, 0.90f, 0.90f, 0.70f, 0.56f, 0.42f, 0.08f, 0.025f);
                // Recessed mechanical conveyor chute cross
                s.DrawRect(0.32f, 0.06f, 0.36f, 0.88f, new Color(0.24f, 0.26f, 0.28f), 0.60f, 0.38f, -0.20f);
                s.DrawRect(0.06f, 0.32f, 0.88f, 0.36f, new Color(0.24f, 0.26f, 0.28f), 0.60f, 0.38f, -0.20f);
                // Roller slats & munition-type stripe
                s.DrawLouvers(0.35f, 0.10f, 0.30f, 0.80f, 7, horizontal: true);
                s.DrawRect(0.10f, 0.45f, 0.80f, 0.10f, stripeCol, 0.55f, 0.48f, 0.06f);
                s.DrawEmissiveLed(0.50f, 0.50f, 0.045f, ledCol);
                s.DrawCornerRivets(0.10f);
            }

            PaintFace(c.QFront(), 91);
            PaintFace(c.QBack(), 92);
            PaintFace(c.QTop(), 93);
            PaintFace(c.QSide(), 94);
        }

        // --- 7D. ROCKET / MISSILE MAGAZINE DEPOT ---
        private static void PaintRocketDepotAtlas(PbrCanvas c)
        {
            Color rocketRed = new Color(0.95f, 0.20f, 0.16f);
            Color missileWhite = new Color(0.92f, 0.94f, 0.96f);

            SubCanvas top = c.QTop();
            top.FillBasePlate(0.76f, 0.50f, 0.40f, 0.045f, 95);
            top.DrawHazardStripes(0.04f, 0.04f, 0.92f, 0.92f, 11f);
            top.DrawBeveledPanel(0.14f, 0.14f, 0.72f, 0.72f, 0.74f, 0.52f, 0.42f, 0.14f, 0.03f);
            // 2x2 rocket silo caps
            float[] rx = { 0.34f, 0.66f };
            float[] ry = { 0.34f, 0.66f };
            foreach (float x in rx)
                foreach (float y in ry)
                {
                    top.DrawCircle(x, y, 0.12f, new Color(0.24f, 0.25f, 0.28f), 0.70f, 0.45f, -0.16f);
                    top.DrawCircle(x, y, 0.07f, rocketRed, 0.55f, 0.52f, 0.08f);
                }
            top.DrawEmissiveLed(0.50f, 0.50f, 0.035f, rocketRed);

            void PaintRocketWall(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.76f, 0.50f, 0.40f, 0.045f, seed);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.78f, 0.52f, 0.42f, 0.14f, 0.03f);
                s.DrawRect(0.08f, 0.80f, 0.84f, 0.10f, rocketRed, 0.50f, 0.48f, 0.06f);
                s.DrawRect(0.08f, 0.10f, 0.84f, 0.10f, rocketRed, 0.50f, 0.48f, 0.06f);
                s.DrawRect(0.12f, 0.24f, 0.76f, 0.52f, new Color(0.18f, 0.20f, 0.24f), 0.55f, 0.38f, -0.18f);
                // 3 racked white-body / red-nose rockets
                for (int k = 0; k < 3; k++)
                {
                    float x = 0.20f + k * 0.24f;
                    s.DrawRect(x, 0.28f, 0.12f, 0.32f, missileWhite, 0.75f, 0.62f, 0.06f);
                    s.DrawRect(x + 0.02f, 0.60f, 0.08f, 0.12f, rocketRed, 0.65f, 0.55f, 0.08f);
                }
                s.DrawEmissiveLed(0.86f, 0.85f, 0.032f, rocketRed);
            }

            PaintRocketWall(c.QFront(), 96);
            PaintRocketWall(c.QSide(), 97);
            PaintRocketWall(c.QBack(), 98);
        }

        // --- 7E. ENERGY WEAPON BASE HUB ---
        private static void PaintEnergyHubAtlas(PbrCanvas c)
        {
            Color hubCyan = new Color(0.20f, 0.92f, 1.0f);
            void PaintFace(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.80f, 0.70f, 0.58f, 0.035f, seed);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.82f, 0.72f, 0.58f, 0.14f, 0.03f);
                s.DrawCircle(0.50f, 0.50f, 0.34f, new Color(0.16f, 0.22f, 0.30f), 0.78f, 0.62f, -0.18f);
                s.DrawEmissiveRing(0.50f, 0.50f, 0.30f, 0.22f, hubCyan);
                s.DrawEmissiveCircle(0.50f, 0.50f, 0.11f, Color.white);
                s.DrawCornerRivets(0.10f);
            }

            PaintFace(c.QFront(), 101);
            PaintFace(c.QBack(), 102);
            PaintFace(c.QTop(), 103);
            PaintFace(c.QSide(), 104);
        }

        // --- 7F. ENERGY WEAPON UPGRADE MODULES ---
        private static void PaintEnergyUpgradeAtlas(PbrCanvas c, Color glowCol, int variantSeed)
        {
            void PaintFace(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.78f, 0.68f, 0.56f, 0.035f, seed);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.80f, 0.70f, 0.56f, 0.14f, 0.03f);
                s.DrawRect(0.10f, 0.78f, 0.80f, 0.09f, glowCol, 0.60f, 0.58f, 0.08f);
                s.DrawRect(0.14f, 0.16f, 0.72f, 0.56f, new Color(0.14f, 0.18f, 0.24f), 0.76f, 0.52f, -0.20f);
                for (int k = 0; k < 3; k++)
                {
                    float x = 0.20f + k * 0.22f;
                    s.DrawEmissiveRect(x, 0.22f, 0.14f, 0.44f, glowCol);
                }
                s.DrawCornerRivets(0.09f);
            }

            PaintFace(c.QFront(), 110 + variantSeed * 4);
            PaintFace(c.QBack(), 111 + variantSeed * 4);
            PaintFace(c.QTop(), 112 + variantSeed * 4);
            PaintFace(c.QSide(), 113 + variantSeed * 4);
        }

        // --- 4. ION ENGINE THRUSTER 1x1x2 (2x2 Directional Atlas) ---
        private static void PaintEngineAtlas(PbrCanvas c)
        {
            Color ionBlue = new Color(0.15f, 0.78f, 1.0f);
            Color ionCore = new Color(0.55f, 0.94f, 1.0f);

            // BACK (-Z, Exhaust Nozzle!): Glowing concentric ion thruster bell
            SubCanvas back = c.QBack();
            back.FillBasePlate(0.68f, 0.72f, 0.52f, 0.045f, 41);
            back.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.72f, 0.74f, 0.52f, 0.12f, 0.03f);
            // Dark outer scorched nozzle ring
            back.DrawCircle(0.50f, 0.50f, 0.42f, new Color(0.22f, 0.24f, 0.28f), 0.82f, 0.62f, -0.22f);
            back.DrawRing(0.50f, 0.50f, 0.42f, 0.35f, new Color(0.54f, 0.56f, 0.60f), 0.86f, 0.65f, 0.14f);
            // Concentric glowing plasma rings
            back.DrawEmissiveRing(0.50f, 0.50f, 0.32f, 0.23f, ionBlue);
            back.DrawEmissiveCircle(0.50f, 0.50f, 0.16f, ionCore);
            // Crosshair turbine struts over nozzle
            back.DrawRect(0.47f, 0.14f, 0.06f, 0.72f, new Color(0.26f, 0.28f, 0.32f), 0.82f, 0.55f, 0.05f, clearEmission: true);
            back.DrawRect(0.14f, 0.47f, 0.72f, 0.06f, new Color(0.26f, 0.28f, 0.32f), 0.82f, 0.55f, 0.05f, clearEmission: true);
            // Re-illuminate bright center emitter hub
            back.DrawEmissiveCircle(0.50f, 0.50f, 0.085f, ionCore);

            // FRONT (+Z, Intake): Armored plasma intake grille
            SubCanvas front = c.QFront();
            front.FillBasePlate(0.80f, 0.66f, 0.50f, 0.04f, 42);
            front.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.82f, 0.66f, 0.50f, 0.12f, 0.03f);
            front.DrawRect(0.14f, 0.14f, 0.72f, 0.72f, new Color(0.22f, 0.26f, 0.32f), 0.76f, 0.42f, -0.18f);
            front.DrawLouvers(0.18f, 0.18f, 0.64f, 0.64f, 7, horizontal: true);
            front.DrawEmissiveRect(0.22f, 0.47f, 0.56f, 0.06f, ionBlue * 0.65f);

            // TOP (+Y): Forward (+Z) is top, Back (-Z exhaust) is bottom!
            SubCanvas top = c.QTop();
            top.FillBasePlate(0.80f, 0.66f, 0.52f, 0.04f, 43);
            top.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.82f, 0.68f, 0.52f, 0.10f, 0.03f);
            // Hazard caution strip at rear exhaust end (bottom of top quadrant)
            top.DrawHazardStripes(0.06f, 0.06f, 0.88f, 0.13f, stripeFreq: 9f);
            // Twin glowing plasma conduits running front-to-back
            top.DrawRect(0.22f, 0.24f, 0.12f, 0.66f, new Color(0.20f, 0.24f, 0.30f), 0.75f, 0.45f, -0.14f);
            top.DrawRect(0.66f, 0.24f, 0.12f, 0.66f, new Color(0.20f, 0.24f, 0.30f), 0.75f, 0.45f, -0.14f);
            top.DrawEmissiveRect(0.25f, 0.27f, 0.06f, 0.60f, ionBlue * 0.95f);
            top.DrawEmissiveRect(0.69f, 0.27f, 0.06f, 0.60f, ionBlue * 0.95f);
            // Central radiator fins
            top.DrawLouvers(0.39f, 0.26f, 0.22f, 0.62f, 8, horizontal: true);

            // SIDES & BOTTOM: u=0 is Back (-Z exhaust), u=1 is Front (+Z intake)
            SubCanvas side = c.QSide();
            side.FillBasePlate(0.80f, 0.66f, 0.52f, 0.04f, 44);
            side.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.82f, 0.68f, 0.52f, 0.10f, 0.03f);
            // Exhaust warning collar on left (u=0 -> rear nozzle end)
            side.DrawHazardStripes(0.06f, 0.08f, 0.13f, 0.84f, stripeFreq: 9f);
            // Horizontal plasma cooling channel glowing electric blue
            side.DrawRect(0.24f, 0.40f, 0.66f, 0.20f, new Color(0.20f, 0.25f, 0.32f), 0.76f, 0.48f, -0.16f);
            side.DrawEmissiveRect(0.27f, 0.45f, 0.60f, 0.10f, ionBlue);
            // Ribbed vertical cowling ribs above & below
            side.DrawLouvers(0.26f, 0.66f, 0.62f, 0.22f, 7, horizontal: false);
            side.DrawLouvers(0.26f, 0.12f, 0.62f, 0.22f, 7, horizontal: false);
        }

        // --- 5. FUSION REACTOR (2x2 Directional Atlas) ---
        private static void PaintReactorAtlas(PbrCanvas c)
        {
            Color fusionTeal = new Color(0.12f, 0.96f, 0.82f);
            Color fusionHot = new Color(0.65f, 1.0f, 0.96f);
            Color warnAmber = new Color(1.0f, 0.72f, 0.10f);

            // Shared magnetic core window painter for Front & Sides
            void PaintCoreWall(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.76f, 0.68f, 0.50f, 0.04f, seed);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.78f, 0.70f, 0.50f, 0.14f, 0.03f);
                // Top & bottom radiation hazard accents
                s.DrawHazardStripes(0.10f, 0.07f, 0.80f, 0.09f, 10f);
                s.DrawHazardStripes(0.10f, 0.84f, 0.80f, 0.09f, 10f);
                // Recessed glowing plasma core chamber
                s.DrawRect(0.14f, 0.20f, 0.72f, 0.60f, new Color(0.12f, 0.22f, 0.24f), 0.75f, 0.55f, -0.22f);
                s.DrawEmissiveRect(0.18f, 0.24f, 0.64f, 0.52f, fusionTeal * 0.85f);
                s.DrawEmissiveRect(0.28f, 0.32f, 0.44f, 0.36f, fusionHot);
                // Heavy armored containment bars over the glowing core
                s.DrawRect(0.32f, 0.18f, 0.07f, 0.64f, new Color(0.42f, 0.45f, 0.48f), 0.84f, 0.58f, 0.12f, clearEmission: true);
                s.DrawRect(0.61f, 0.18f, 0.07f, 0.64f, new Color(0.42f, 0.45f, 0.48f), 0.84f, 0.58f, 0.12f, clearEmission: true);
                s.DrawRect(0.14f, 0.46f, 0.72f, 0.08f, new Color(0.42f, 0.45f, 0.48f), 0.84f, 0.58f, 0.14f, clearEmission: true);
                s.DrawCornerRivets(0.08f);
            }

            PaintCoreWall(c.QFront(), 51);
            PaintCoreWall(c.QSide(), 52);

            // TOP (+Y): Circular fusion magnetic containment cap
            SubCanvas top = c.QTop();
            top.FillBasePlate(0.76f, 0.68f, 0.50f, 0.04f, 53);
            top.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.78f, 0.70f, 0.50f, 0.14f, 0.03f);
            top.DrawCircle(0.50f, 0.50f, 0.38f, new Color(0.22f, 0.26f, 0.28f), 0.80f, 0.58f, -0.18f);
            top.DrawEmissiveRing(0.50f, 0.50f, 0.33f, 0.24f, fusionTeal);
            top.DrawEmissiveCircle(0.50f, 0.50f, 0.15f, fusionHot);
            // 4 diagonal clamp brackets
            top.DrawRect(0.46f, 0.10f, 0.08f, 0.22f, new Color(0.56f, 0.58f, 0.62f), 0.82f, 0.55f, 0.16f, clearEmission: true);
            top.DrawRect(0.46f, 0.68f, 0.08f, 0.22f, new Color(0.56f, 0.58f, 0.62f), 0.82f, 0.55f, 0.16f, clearEmission: true);
            top.DrawRect(0.10f, 0.46f, 0.22f, 0.08f, new Color(0.56f, 0.58f, 0.62f), 0.82f, 0.55f, 0.16f, clearEmission: true);
            top.DrawRect(0.68f, 0.46f, 0.22f, 0.08f, new Color(0.56f, 0.58f, 0.62f), 0.82f, 0.55f, 0.16f, clearEmission: true);
            top.DrawEmissiveLed(0.14f, 0.14f, 0.032f, warnAmber);
            top.DrawEmissiveLed(0.86f, 0.14f, 0.032f, warnAmber);
            top.DrawEmissiveLed(0.14f, 0.86f, 0.032f, warnAmber);
            top.DrawEmissiveLed(0.86f, 0.86f, 0.032f, warnAmber);

            // BACK (-Z): Heat-exchanger bus panel
            SubCanvas back = c.QBack();
            back.FillBasePlate(0.76f, 0.68f, 0.50f, 0.04f, 54);
            back.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.78f, 0.70f, 0.50f, 0.12f, 0.03f);
            back.DrawLouvers(0.14f, 0.18f, 0.72f, 0.64f, 8, horizontal: true);
            back.DrawEmissiveRect(0.18f, 0.47f, 0.64f, 0.06f, fusionTeal * 0.85f);
            back.DrawCornerRivets(0.08f);
        }

        // --- 6. SHIELD GENERATOR (2x2 Directional Atlas) ---
        private static void PaintShieldAtlas(PbrCanvas c)
        {
            Color shieldBlue = new Color(0.24f, 0.56f, 1.0f);
            Color shieldBright = new Color(0.52f, 0.86f, 1.0f);
            Color copperCoil = new Color(0.86f, 0.56f, 0.26f);

            // TOP (+Y): Glowing hexagonal field emitter array
            SubCanvas top = c.QTop();
            top.FillBasePlate(0.82f, 0.62f, 0.54f, 0.035f, 61);
            top.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.84f, 0.64f, 0.56f, 0.14f, 0.03f);
            top.DrawCircle(0.50f, 0.50f, 0.40f, new Color(0.16f, 0.24f, 0.40f), 0.76f, 0.72f, -0.16f);
            top.DrawHexGrid(0.50f, 0.50f, 0.37f, cellSize: 0.12f, lineColor: shieldBright, emissive: shieldBlue);
            top.DrawRing(0.50f, 0.50f, 0.41f, 0.35f, copperCoil, 0.88f, 0.70f, 0.16f);
            top.DrawEmissiveRing(0.50f, 0.50f, 0.19f, 0.14f, shieldBright);

            // FRONT & SIDES: High-voltage capacitor banks + copper field coils
            void PaintCapacitorWall(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.82f, 0.62f, 0.54f, 0.035f, seed);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.84f, 0.64f, 0.56f, 0.12f, 0.03f);
                // Copper horizontal busbars
                s.DrawRect(0.10f, 0.74f, 0.80f, 0.10f, copperCoil, 0.88f, 0.68f, 0.10f);
                s.DrawRect(0.10f, 0.16f, 0.80f, 0.10f, copperCoil, 0.88f, 0.68f, 0.10f);
                // 4 vertical glowing shield charge columns
                for (int k = 0; k < 4; k++)
                {
                    float x = 0.16f + k * 0.19f;
                    s.DrawRect(x, 0.29f, 0.11f, 0.42f, new Color(0.16f, 0.22f, 0.34f), 0.72f, 0.60f, -0.14f);
                    s.DrawEmissiveRect(x + 0.025f, 0.32f, 0.06f, 0.36f, shieldBlue);
                }
                s.DrawCornerRivets(0.08f);
            }

            PaintCapacitorWall(c.QFront(), 62);
            PaintCapacitorWall(c.QSide(), 63);

            // BACK (-Z): Regulator panel
            SubCanvas back = c.QBack();
            back.FillBasePlate(0.80f, 0.62f, 0.52f, 0.035f, 64);
            back.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.82f, 0.64f, 0.52f, 0.12f, 0.03f);
            back.DrawLouvers(0.16f, 0.20f, 0.68f, 0.60f, 6, horizontal: true);
            back.DrawEmissiveCircle(0.50f, 0.50f, 0.11f, shieldBlue);
        }

        // --- 7. AMMO DEPOT (2x2 Directional Atlas) ---
        private static void PaintAmmoDepotAtlas(PbrCanvas c)
        {
            Color ordnanceRed = new Color(0.92f, 0.22f, 0.18f);
            Color brassShell = new Color(0.88f, 0.74f, 0.34f);

            // TOP (+Y): Armored ordnance hatch with bold yellow/black hazard frame + red volatile diamond
            SubCanvas top = c.QTop();
            top.FillBasePlate(0.78f, 0.48f, 0.38f, 0.045f, 71);
            top.DrawHazardStripes(0.04f, 0.04f, 0.92f, 0.92f, 11f);
            top.DrawBeveledPanel(0.15f, 0.15f, 0.70f, 0.70f, 0.76f, 0.50f, 0.40f, 0.16f, 0.03f);
            top.DrawDiamond(0.50f, 0.50f, 0.21f, ordnanceRed, 0.45f, 0.48f, 0.08f);
            top.DrawDiamond(0.50f, 0.50f, 0.12f, new Color(0.96f, 0.82f, 0.18f), 0.50f, 0.52f, 0.12f);
            top.DrawEmissiveLed(0.22f, 0.22f, 0.032f, ordnanceRed);
            top.DrawEmissiveLed(0.78f, 0.78f, 0.032f, ordnanceRed);

            // FRONT & SIDES: Reinforced munitions rack with visible brass shells + hazard bands
            void PaintAmmoWall(SubCanvas s, int seed)
            {
                s.FillBasePlate(0.78f, 0.48f, 0.38f, 0.045f, seed);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.80f, 0.50f, 0.40f, 0.14f, 0.03f);
                s.DrawHazardStripes(0.08f, 0.78f, 0.84f, 0.12f, 10f);
                s.DrawHazardStripes(0.08f, 0.10f, 0.84f, 0.12f, 10f);
                // Recessed shell storage bay
                s.DrawRect(0.12f, 0.26f, 0.76f, 0.48f, new Color(0.22f, 0.24f, 0.22f), 0.55f, 0.35f, -0.18f);
                // 5 vertical brass artillery shells racked inside
                for (int k = 0; k < 5; k++)
                {
                    float sx = 0.17f + k * 0.14f;
                    s.DrawRect(sx, 0.30f, 0.09f, 0.30f, brassShell, 0.86f, 0.66f, 0.06f);
                    s.DrawRect(sx + 0.015f, 0.60f, 0.06f, 0.10f, ordnanceRed, 0.60f, 0.50f, 0.08f);
                }
                // Cross-bar retaining strap
                s.DrawRect(0.12f, 0.46f, 0.76f, 0.06f, new Color(0.40f, 0.42f, 0.44f), 0.70f, 0.45f, 0.12f);
                s.DrawEmissiveLed(0.86f, 0.84f, 0.032f, ordnanceRed);
            }

            PaintAmmoWall(c.QFront(), 72);
            PaintAmmoWall(c.QSide(), 73);

            // BACK (-Z): Blast bulkhead with red ordnance band
            SubCanvas back = c.QBack();
            back.FillBasePlate(0.76f, 0.48f, 0.38f, 0.045f, 74);
            back.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.78f, 0.50f, 0.40f, 0.12f, 0.03f);
            back.DrawRect(0.10f, 0.44f, 0.80f, 0.12f, ordnanceRed, 0.45f, 0.45f, 0.04f);
            back.DrawCornerRivets(0.09f);
        }

        // --- 8-11. TURRET MOUNTS (Artillery, Ion, Flak, Missile — 2x2 Directional Atlas) ---
        private enum TurretStyle { Artillery, Ion, Flak, Missile, Laser, FixedLaser }

        private static void PaintTurretAtlas(PbrCanvas c, Color accent, TurretStyle style)
        {
            int seedBase = 80 + (int)style * 10;

            // TOP (+Y): Circular turret gear ring + class-specific markings + forward (+Z = top) indicator!
            SubCanvas top = c.QTop();
            top.FillBasePlate(0.82f, 0.64f, 0.50f, 0.04f, seedBase);
            top.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.84f, 0.66f, 0.50f, 0.14f, 0.03f);

            if (style == TurretStyle.Missile)
            {
                // 2x2 armored missile silo cells on top
                float[] cx = { 0.16f, 0.54f };
                float[] cy = { 0.16f, 0.54f };
                foreach (float x in cx)
                {
                    foreach (float y in cy)
                    {
                        top.DrawBeveledPanel(x, y, 0.30f, 0.30f, 0.62f, 0.62f, 0.44f, -0.10f, 0.025f);
                        top.DrawRect(x + 0.04f, y + 0.04f, 0.22f, 0.05f, accent, 0.50f, 0.50f, 0.02f);
                    }
                }
                // Forward direction bar at top (+Z)
                top.DrawEmissiveRect(0.32f, 0.88f, 0.36f, 0.05f, accent);
            }
            else
            {
                // Circular turret slewing ring
                top.DrawCircle(0.50f, 0.48f, 0.37f, new Color(0.32f, 0.35f, 0.38f), 0.78f, 0.55f, -0.14f);
                top.DrawRing(0.50f, 0.48f, 0.37f, 0.30f, accent * 0.9f, 0.65f, 0.55f, 0.14f);
                top.DrawCircle(0.50f, 0.48f, 0.26f, new Color(0.76f, 0.78f, 0.82f), 0.72f, 0.54f, 0.10f);

                // Forward barrel/sight alignment slot pointing UP (+Z)
                if (style == TurretStyle.Artillery)
                {
                    top.DrawRect(0.43f, 0.46f, 0.14f, 0.44f, new Color(0.28f, 0.30f, 0.34f), 0.84f, 0.58f, 0.16f);
                    top.DrawEmissiveRect(0.46f, 0.76f, 0.08f, 0.12f, accent);
                }
                else if (style == TurretStyle.Ion)
                {
                    top.DrawRect(0.36f, 0.46f, 0.08f, 0.42f, new Color(0.30f, 0.34f, 0.38f), 0.82f, 0.60f, 0.14f);
                    top.DrawRect(0.56f, 0.46f, 0.08f, 0.42f, new Color(0.30f, 0.34f, 0.38f), 0.82f, 0.60f, 0.14f);
                    top.DrawEmissiveRect(0.46f, 0.44f, 0.08f, 0.40f, accent);
                }
                else if (style == TurretStyle.Laser)
                {
                    top.DrawRect(0.37f, 0.44f, 0.08f, 0.46f, new Color(0.24f, 0.28f, 0.34f), 0.85f, 0.62f, 0.16f);
                    top.DrawRect(0.55f, 0.44f, 0.08f, 0.46f, new Color(0.24f, 0.28f, 0.34f), 0.85f, 0.62f, 0.16f);
                    top.DrawEmissiveRect(0.39f, 0.56f, 0.04f, 0.30f, accent);
                    top.DrawEmissiveRect(0.57f, 0.56f, 0.04f, 0.30f, accent);
                }
                else if (style == TurretStyle.FixedLaser)
                {
                    // Heavy casemate top deck with forward-pointing laser emitter chevrons (no circular turret ring)
                    top.DrawBeveledPanel(0.12f, 0.12f, 0.76f, 0.76f, 0.78f, 0.68f, 0.54f, 0.16f, 0.04f);
                    top.DrawRect(0.26f, 0.22f, 0.16f, 0.58f, new Color(0.22f, 0.26f, 0.32f), 0.84f, 0.60f, 0.14f);
                    top.DrawRect(0.58f, 0.22f, 0.16f, 0.58f, new Color(0.22f, 0.26f, 0.32f), 0.84f, 0.60f, 0.14f);
                    top.DrawEmissiveRect(0.30f, 0.58f, 0.08f, 0.26f, accent);
                    top.DrawEmissiveRect(0.62f, 0.58f, 0.08f, 0.26f, accent);
                }
                else // Flak PD
                {
                    // Crosshair radar + quad port dots
                    top.DrawEmissiveRing(0.50f, 0.48f, 0.17f, 0.13f, accent * 0.9f);
                    top.DrawRect(0.38f, 0.62f, 0.05f, 0.28f, new Color(0.26f, 0.28f, 0.30f), 0.82f, 0.58f, 0.14f);
                    top.DrawRect(0.45f, 0.62f, 0.05f, 0.28f, new Color(0.26f, 0.28f, 0.30f), 0.82f, 0.58f, 0.14f);
                    top.DrawRect(0.52f, 0.62f, 0.05f, 0.28f, new Color(0.26f, 0.28f, 0.30f), 0.82f, 0.58f, 0.14f);
                    top.DrawRect(0.59f, 0.62f, 0.05f, 0.28f, new Color(0.26f, 0.28f, 0.30f), 0.82f, 0.58f, 0.14f);
                }
            }

            // FRONT (+Z): Gunshield / launch port + targeting optic
            SubCanvas front = c.QFront();
            front.FillBasePlate(0.82f, 0.66f, 0.52f, 0.04f, seedBase + 1);
            front.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.84f, 0.66f, 0.52f, 0.14f, 0.03f);
            front.DrawRect(0.08f, 0.78f, 0.84f, 0.10f, accent, 0.52f, 0.54f, 0.06f);

            if (style == TurretStyle.Missile)
            {
                // 4 circular torpedo/missile launch tubes
                float[] tx = { 0.32f, 0.68f };
                float[] ty = { 0.30f, 0.58f };
                foreach (float x in tx)
                {
                    foreach (float y in ty)
                    {
                        front.DrawCircle(x, y, 0.12f, new Color(0.14f, 0.15f, 0.18f), 0.70f, 0.38f, -0.24f);
                        front.DrawRing(x, y, 0.13f, 0.10f, new Color(0.68f, 0.70f, 0.74f), 0.82f, 0.62f, 0.10f);
                        front.DrawEmissiveLed(x + 0.09f, y + 0.09f, 0.025f, accent);
                    }
                }
            }
            else
            {
                // Armored gun mantlet + glowing targeting lens
                front.DrawRect(0.20f, 0.26f, 0.60f, 0.42f, new Color(0.30f, 0.33f, 0.38f), 0.80f, 0.55f, -0.14f);
                front.DrawCircle(0.50f, 0.47f, 0.16f, new Color(0.14f, 0.16f, 0.20f), 0.82f, 0.45f, -0.24f);
                front.DrawEmissiveRing(0.50f, 0.47f, 0.15f, 0.11f, accent);
                front.DrawEmissiveLed(0.26f, 0.58f, 0.038f, accent);
            }

            // SIDES & BOTTOM: Armored turret cheek with class color stripe & vents
            SubCanvas side = c.QSide();
            side.FillBasePlate(0.82f, 0.64f, 0.50f, 0.04f, seedBase + 2);
            side.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.84f, 0.66f, 0.50f, 0.12f, 0.03f);
            side.DrawRect(0.08f, 0.72f, 0.84f, 0.12f, accent, 0.55f, 0.55f, 0.06f);
            side.DrawLouvers(0.14f, 0.22f, 0.46f, 0.38f, 5, horizontal: true);
            side.DrawEmissiveRect(0.68f, 0.34f, 0.18f, 0.12f, accent * 0.85f);
            side.DrawCornerRivets(0.08f);

            // BACK (-Z): Bustle / ammo feed / capacitor pack
            SubCanvas back = c.QBack();
            back.FillBasePlate(0.78f, 0.62f, 0.48f, 0.04f, seedBase + 3);
            back.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.80f, 0.64f, 0.48f, 0.12f, 0.03f);
            back.DrawLouvers(0.18f, 0.18f, 0.64f, 0.44f, 5, horizontal: true);
            back.DrawEmissiveRect(0.24f, 0.74f, 0.52f, 0.08f, accent * 0.9f);
            back.DrawCornerRivets(0.08f);
        }

        // --- 12. REACTION-WHEEL GYROSCOPE STABILIZER (Golden-Teal Concentric Gimbal Rings) ---
        private static void PaintGyroscopeAtlas(PbrCanvas c)
        {
            Color gyroGold = new Color(0.98f, 0.78f, 0.24f);
            Color gyroTeal = new Color(0.18f, 0.88f, 0.82f);

            SubCanvas[] faces = { c.QTop(), c.QFront(), c.QSide(), c.QBack() };
            for (int f = 0; f < faces.Length; f++)
            {
                SubCanvas s = faces[f];
                s.FillBasePlate(0.76f, 0.68f, 0.56f, 0.04f, 150 + f);
                s.DrawBeveledPanel(0.04f, 0.04f, 0.92f, 0.92f, 0.80f, 0.70f, 0.56f, 0.14f, 0.03f);
                // Recessed gyroscope flywheel housing
                s.DrawCircle(0.50f, 0.50f, 0.36f, new Color(0.18f, 0.21f, 0.26f), 0.82f, 0.55f, -0.18f);
                // Outer spinning golden reaction ring
                s.DrawRing(0.50f, 0.50f, 0.34f, 0.27f, gyroGold, 0.86f, 0.72f, 0.14f);
                // Inner glowing stabilization magnetic bearing
                s.DrawEmissiveRing(0.50f, 0.50f, 0.21f, 0.16f, gyroTeal);
                s.DrawCircle(0.50f, 0.50f, 0.10f, new Color(0.68f, 0.72f, 0.76f), 0.85f, 0.68f, 0.12f);
                // Cardinal stabilizer struts
                s.DrawRect(0.47f, 0.12f, 0.06f, 0.14f, new Color(0.32f, 0.35f, 0.40f), 0.82f, 0.55f, 0.10f);
                s.DrawRect(0.47f, 0.74f, 0.06f, 0.14f, new Color(0.32f, 0.35f, 0.40f), 0.82f, 0.55f, 0.10f);
                s.DrawRect(0.12f, 0.47f, 0.14f, 0.06f, new Color(0.32f, 0.35f, 0.40f), 0.82f, 0.55f, 0.10f);
                s.DrawRect(0.74f, 0.47f, 0.14f, 0.06f, new Color(0.32f, 0.35f, 0.40f), 0.82f, 0.55f, 0.10f);
                s.DrawCornerRivets(0.08f);
            }
        }

        // =========================================================================
        // FILE & IMPORTER HELPERS
        // =========================================================================

        private static void EnsureFolder(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        private static void WritePng(string assetPath, Texture2D tex)
        {
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            string fullPath = Path.GetFullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllBytes(fullPath, png);
        }

        private static void ConfigureImporter(string assetPath, bool isNormal, bool isSrgb)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            bool dirty = false;
            TextureImporterType targetType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != targetType) { importer.textureType = targetType; dirty = true; }
            if (importer.sRGBTexture != isSrgb) { importer.sRGBTexture = isSrgb; dirty = true; }
            if (importer.wrapMode != TextureWrapMode.Repeat) { importer.wrapMode = TextureWrapMode.Repeat; dirty = true; }
            if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; dirty = true; }
            if (importer.anisoLevel != 8) { importer.anisoLevel = 8; dirty = true; }
            if (importer.maxTextureSize != TexSize) { importer.maxTextureSize = TexSize; dirty = true; }
            if (!isNormal && !isSrgb && importer.alphaSource != TextureImporterAlphaSource.FromInput)
            {
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                dirty = true;
            }

            if (dirty) importer.SaveAndReimport();
        }

        // =========================================================================
        // PROCEDURAL PBR DRAWING CANVAS
        // =========================================================================

        private sealed class PbrCanvas
        {
            public readonly int Size;
            public readonly Color[] Albedo;
            public readonly float[] Height;
            public readonly float[] Metallic;
            public readonly float[] Smoothness;
            public readonly Color[] Emission;

            public PbrCanvas(int size)
            {
                Size = size;
                int len = size * size;
                Albedo = new Color[len];
                Height = new float[len];
                Metallic = new float[len];
                Smoothness = new float[len];
                Emission = new Color[len];
            }

            public SubCanvas Full() => new SubCanvas(this, 0, 0, Size);
            public SubCanvas QFront() => new SubCanvas(this, 0, Size / 2, Size / 2);
            public SubCanvas QBack() => new SubCanvas(this, Size / 2, Size / 2, Size / 2);
            public SubCanvas QTop() => new SubCanvas(this, 0, 0, Size / 2);
            public SubCanvas QSide() => new SubCanvas(this, Size / 2, 0, Size / 2);

            public Texture2D BuildAlbedoTexture()
            {
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                tex.SetPixels(Albedo);
                tex.Apply();
                return tex;
            }

            public Texture2D BuildMaskTexture()
            {
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false, linear: true);
                var cols = new Color[Size * Size];
                for (int i = 0; i < cols.Length; i++)
                {
                    float m = Mathf.Clamp01(Metallic[i]);
                    float s = Mathf.Clamp01(Smoothness[i]);
                    cols[i] = new Color(m, m, m, s);
                }
                tex.SetPixels(cols);
                tex.Apply();
                return tex;
            }

            public Texture2D BuildEmissionTexture()
            {
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                tex.SetPixels(Emission);
                tex.Apply();
                return tex;
            }

            public Texture2D BuildNormalTexture(float strength)
            {
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false, linear: true);
                var cols = new Color[Size * Size];

                for (int y = 0; y < Size; y++)
                {
                    int ym = (y - 1 + Size) % Size;
                    int yp = (y + 1) % Size;

                    for (int x = 0; x < Size; x++)
                    {
                        int xm = (x - 1 + Size) % Size;
                        int xp = (x + 1) % Size;

                        // Sobel 3x3 gradient
                        float tl = Height[yp * Size + xm];
                        float t  = Height[yp * Size + x];
                        float tr = Height[yp * Size + xp];
                        float l  = Height[y  * Size + xm];
                        float r  = Height[y  * Size + xp];
                        float bl = Height[ym * Size + xm];
                        float b  = Height[ym * Size + x];
                        float br = Height[ym * Size + xp];

                        float dx = (tr + 2f * r + br) - (tl + 2f * l + bl);
                        float dy = (tl + 2f * t + tr) - (bl + 2f * b + br);

                        Vector3 n = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
                        cols[y * Size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                    }
                }

                tex.SetPixels(cols);
                tex.Apply();
                return tex;
            }
        }

        private readonly struct SubCanvas
        {
            private readonly PbrCanvas _c;
            private readonly int _ox;
            private readonly int _oy;
            private readonly int _size;

            public SubCanvas(PbrCanvas canvas, int ox, int oy, int size)
            {
                _c = canvas;
                _ox = ox;
                _oy = oy;
                _size = size;
            }

            private int Idx(int lx, int ly) => (_oy + ly) * _c.Size + (_ox + lx);

            private static float Hash(int x, int y, int seed)
            {
                unchecked
                {
                    int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                    h = (h ^ (h >> 13)) * 1274126177;
                    return ((h ^ (h >> 16)) & 0x7FFFFFFF) / (float)0x7FFFFFFF;
                }
            }

            public void FillBasePlate(float lum, float metallic, float smoothness, float grainStrength, int seed)
            {
                for (int y = 0; y < _size; y++)
                {
                    for (int x = 0; x < _size; x++)
                    {
                        // Subtle directional brushed metal grain
                        float fine = (Hash(x, y, seed) - 0.5f) * grainStrength;
                        float streak = (Hash(x / 6, y, seed + 7) - 0.5f) * (grainStrength * 0.7f);
                        float v = Mathf.Clamp01(lum + fine + streak);

                        int idx = Idx(x, y);
                        _c.Albedo[idx] = new Color(v, v, v * 1.015f, 1f);
                        _c.Height[idx] = 0.5f + fine * 0.35f;
                        _c.Metallic[idx] = metallic;
                        _c.Smoothness[idx] = Mathf.Clamp01(smoothness + fine * 0.5f);
                        _c.Emission[idx] = Color.black;
                    }
                }
            }

            public void DrawBeveledPanel(float nx, float ny, float nw, float nh, float lum, float metallic, float smoothness, float heightOffset, float bevel)
            {
                int x0 = Mathf.Clamp(Mathf.RoundToInt(nx * _size), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.RoundToInt(ny * _size), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.RoundToInt((nx + nw) * _size), 0, _size);
                int y1 = Mathf.Clamp(Mathf.RoundToInt((ny + nh) * _size), 0, _size);
                float bevPx = Mathf.Max(2f, bevel * _size);

                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        float dEdge = Mathf.Min(Mathf.Min(x - x0, x1 - 1 - x), Mathf.Min(y - y0, y1 - 1 - y));
                        int idx = Idx(x, y);

                        if (dEdge < 1.5f)
                        {
                            // Dark outer seam groove
                            _c.Albedo[idx] = new Color(0.24f, 0.26f, 0.29f, 1f);
                            _c.Height[idx] = 0.22f;
                            _c.Metallic[idx] = 0.25f;
                            _c.Smoothness[idx] = 0.22f;
                        }
                        else
                        {
                            float t = Mathf.Clamp01((dEdge - 1.5f) / bevPx);
                            float shade = Mathf.Lerp(0.86f, 1.0f, t);
                            float curLum = lum * shade;
                            float grain = (_c.Height[idx] - 0.5f) * 0.25f;
                            float v = Mathf.Clamp01(curLum + grain);

                            _c.Albedo[idx] = new Color(v, v, v * 1.015f, 1f);
                            _c.Height[idx] = 0.5f + heightOffset * t;
                            _c.Metallic[idx] = metallic;
                            _c.Smoothness[idx] = smoothness;
                        }
                    }
                }
            }

            public void DrawRect(float nx, float ny, float nw, float nh, Color col, float metallic, float smoothness, float heightDelta, bool clearEmission = false)
            {
                int x0 = Mathf.Clamp(Mathf.RoundToInt(nx * _size), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.RoundToInt(ny * _size), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.RoundToInt((nx + nw) * _size), 0, _size);
                int y1 = Mathf.Clamp(Mathf.RoundToInt((ny + nh) * _size), 0, _size);

                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        int idx = Idx(x, y);
                        _c.Albedo[idx] = new Color(col.r, col.g, col.b, 1f);
                        _c.Height[idx] = Mathf.Clamp01(0.5f + heightDelta);
                        _c.Metallic[idx] = metallic;
                        _c.Smoothness[idx] = smoothness;
                        if (clearEmission) _c.Emission[idx] = Color.black;
                    }
                }
            }

            public void DrawEmissiveRect(float nx, float ny, float nw, float nh, Color glow)
            {
                int x0 = Mathf.Clamp(Mathf.RoundToInt(nx * _size), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.RoundToInt(ny * _size), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.RoundToInt((nx + nw) * _size), 0, _size);
                int y1 = Mathf.Clamp(Mathf.RoundToInt((ny + nh) * _size), 0, _size);

                for (int y = y0; y < y1; y++)
                {
                    float fy = (y - y0) / Mathf.Max(1f, (float)(y1 - y0));
                    float cy = 1f - Mathf.Abs(fy * 2f - 1f);
                    for (int x = x0; x < x1; x++)
                    {
                        float fx = (x - x0) / Mathf.Max(1f, (float)(x1 - x0));
                        float cx = 1f - Mathf.Abs(fx * 2f - 1f);
                        float intensity = Mathf.Lerp(0.68f, 1.15f, Mathf.Min(cx, cy) * 0.7f + 0.3f);

                        int idx = Idx(x, y);
                        _c.Albedo[idx] = new Color(glow.r * 0.55f, glow.g * 0.55f, glow.b * 0.55f, 1f);
                        _c.Emission[idx] = glow * intensity;
                        _c.Metallic[idx] = 0.1f;
                        _c.Smoothness[idx] = 0.88f;
                        _c.Height[idx] = 0.36f;
                    }
                }
            }

            public void DrawEmissiveWindow(float nx, float ny, float nw, float nh, Color baseGlass, Color glow)
            {
                int x0 = Mathf.Clamp(Mathf.RoundToInt(nx * _size), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.RoundToInt(ny * _size), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.RoundToInt((nx + nw) * _size), 0, _size);
                int y1 = Mathf.Clamp(Mathf.RoundToInt((ny + nh) * _size), 0, _size);

                for (int y = y0; y < y1; y++)
                {
                    float fy = (y - y0) / Mathf.Max(1f, (float)(y1 - y0));
                    float scanline = ((y & 3) == 0) ? 0.85f : 1.0f;
                    float grad = Mathf.Lerp(0.55f, 1.05f, fy);

                    for (int x = x0; x < x1; x++)
                    {
                        int idx = Idx(x, y);
                        _c.Albedo[idx] = new Color(baseGlass.r, baseGlass.g, baseGlass.b, 1f);
                        _c.Emission[idx] = glow * (grad * scanline);
                        _c.Metallic[idx] = 0.15f;
                        _c.Smoothness[idx] = 0.94f;
                        _c.Height[idx] = 0.34f;
                    }
                }
            }

            public void DrawSeamLineH(float ny, float nx0, float nx1, float thickness)
            {
                DrawRect(nx0, ny - thickness * 0.5f, nx1 - nx0, thickness, new Color(0.24f, 0.26f, 0.30f), 0.25f, 0.22f, -0.32f);
            }

            public void DrawSeamLineV(float nx, float ny0, float ny1, float thickness)
            {
                DrawRect(nx - thickness * 0.5f, ny0, thickness, ny1 - ny0, new Color(0.24f, 0.26f, 0.30f), 0.25f, 0.22f, -0.32f);
            }

            public void DrawDiagonalSeam(float x0, float y0, float x1, float y1, float thickness)
            {
                Vector2 a = new Vector2(x0 * _size, y0 * _size);
                Vector2 b = new Vector2(x1 * _size, y1 * _size);
                Vector2 ab = b - a;
                float lenSqr = Mathf.Max(1f, ab.sqrMagnitude);
                float halfW = Mathf.Max(1.2f, thickness * _size * 0.5f);

                int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, b.x) - halfW - 1), 0, _size - 1);
                int maxX = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, b.x) + halfW + 1), 0, _size - 1);
                int minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, b.y) - halfW - 1), 0, _size - 1);
                int maxY = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, b.y) + halfW + 1), 0, _size - 1);

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        Vector2 p = new Vector2(x, y);
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSqr);
                        float d = Vector2.Distance(p, a + ab * t);
                        if (d <= halfW)
                        {
                            int idx = Idx(x, y);
                            _c.Albedo[idx] = new Color(0.25f, 0.27f, 0.31f, 1f);
                            _c.Height[idx] = 0.20f;
                            _c.Metallic[idx] = 0.28f;
                            _c.Smoothness[idx] = 0.24f;
                        }
                    }
                }
            }

            public void DrawLouvers(float nx, float ny, float nw, float nh, int count, bool horizontal)
            {
                for (int i = 0; i < count; i++)
                {
                    float frac0 = i / (float)count;
                    float frac1 = (i + 0.52f) / count;
                    if (horizontal)
                    {
                        float y = ny + frac0 * nh;
                        float h = (frac1 - frac0) * nh;
                        DrawRect(nx, y, nw, h, new Color(0.22f, 0.25f, 0.29f), 0.45f, 0.28f, -0.26f);
                    }
                    else
                    {
                        float x = nx + frac0 * nw;
                        float w = (frac1 - frac0) * nw;
                        DrawRect(x, ny, w, nh, new Color(0.22f, 0.25f, 0.29f), 0.45f, 0.28f, -0.26f);
                    }
                }
            }

            public void DrawHazardStripes(float nx, float ny, float nw, float nh, float stripeFreq)
            {
                int x0 = Mathf.Clamp(Mathf.RoundToInt(nx * _size), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.RoundToInt(ny * _size), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.RoundToInt((nx + nw) * _size), 0, _size);
                int y1 = Mathf.Clamp(Mathf.RoundToInt((ny + nh) * _size), 0, _size);

                Color yellow = new Color(0.95f, 0.76f, 0.14f, 1f);
                Color charcoal = new Color(0.16f, 0.17f, 0.19f, 1f);

                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        float u = x / (float)_size;
                        float v = y / (float)_size;
                        bool isYellow = Mathf.Repeat((u + v) * stripeFreq, 1f) < 0.5f;
                        int idx = Idx(x, y);
                        _c.Albedo[idx] = isYellow ? yellow : charcoal;
                        _c.Height[idx] = 0.54f;
                        _c.Metallic[idx] = isYellow ? 0.28f : 0.35f;
                        _c.Smoothness[idx] = 0.42f;
                    }
                }
            }

            public void DrawCircle(float ncx, float ncy, float nr, Color col, float metallic, float smoothness, float heightDelta)
            {
                float cx = ncx * _size;
                float cy = ncy * _size;
                float r = nr * _size;
                float r2 = r * r;

                int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - r), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + r), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(cy - r), 0, _size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(cy + r), 0, _size - 1);

                for (int y = y0; y <= y1; y++)
                {
                    float dy = y - cy;
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx;
                        if (dx * dx + dy * dy <= r2)
                        {
                            int idx = Idx(x, y);
                            _c.Albedo[idx] = new Color(col.r, col.g, col.b, 1f);
                            _c.Height[idx] = Mathf.Clamp01(0.5f + heightDelta);
                            _c.Metallic[idx] = metallic;
                            _c.Smoothness[idx] = smoothness;
                        }
                    }
                }
            }

            public void DrawRing(float ncx, float ncy, float outerR, float innerR, Color col, float metallic, float smoothness, float heightDelta)
            {
                float cx = ncx * _size;
                float cy = ncy * _size;
                float ro = outerR * _size;
                float ri = innerR * _size;
                float ro2 = ro * ro;
                float ri2 = ri * ri;

                int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - ro), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + ro), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(cy - ro), 0, _size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(cy + ro), 0, _size - 1);

                for (int y = y0; y <= y1; y++)
                {
                    float dy = y - cy;
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx;
                        float d2 = dx * dx + dy * dy;
                        if (d2 <= ro2 && d2 >= ri2)
                        {
                            int idx = Idx(x, y);
                            _c.Albedo[idx] = new Color(col.r, col.g, col.b, 1f);
                            _c.Height[idx] = Mathf.Clamp01(0.5f + heightDelta);
                            _c.Metallic[idx] = metallic;
                            _c.Smoothness[idx] = smoothness;
                        }
                    }
                }
            }

            public void DrawEmissiveCircle(float ncx, float ncy, float nr, Color glow)
            {
                float cx = ncx * _size;
                float cy = ncy * _size;
                float r = nr * _size;

                int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - r), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + r), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(cy - r), 0, _size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(cy + r), 0, _size - 1);

                for (int y = y0; y <= y1; y++)
                {
                    float dy = y - cy;
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        if (dist <= r)
                        {
                            float falloff = Mathf.Lerp(1.2f, 0.65f, dist / Mathf.Max(1f, r));
                            int idx = Idx(x, y);
                            _c.Albedo[idx] = new Color(glow.r * 0.5f, glow.g * 0.5f, glow.b * 0.5f, 1f);
                            _c.Emission[idx] = glow * falloff;
                            _c.Smoothness[idx] = 0.9f;
                        }
                    }
                }
            }

            public void DrawEmissiveRing(float ncx, float ncy, float outerR, float innerR, Color glow)
            {
                float cx = ncx * _size;
                float cy = ncy * _size;
                float ro = outerR * _size;
                float ri = innerR * _size;
                float mid = (ro + ri) * 0.5f;
                float halfBand = Mathf.Max(1f, (ro - ri) * 0.5f);

                int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - ro), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + ro), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(cy - ro), 0, _size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(cy + ro), 0, _size - 1);

                for (int y = y0; y <= y1; y++)
                {
                    float dy = y - cy;
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        if (dist <= ro && dist >= ri)
                        {
                            float core = 1f - Mathf.Clamp01(Mathf.Abs(dist - mid) / halfBand);
                            int idx = Idx(x, y);
                            _c.Albedo[idx] = new Color(glow.r * 0.55f, glow.g * 0.55f, glow.b * 0.55f, 1f);
                            _c.Emission[idx] = glow * Mathf.Lerp(0.6f, 1.25f, core);
                            _c.Smoothness[idx] = 0.88f;
                        }
                    }
                }
            }

            public void DrawEmissiveLed(float ncx, float ncy, float nr, Color glow)
            {
                DrawCircle(ncx, ncy, nr * 1.35f, new Color(0.22f, 0.24f, 0.28f), 0.78f, 0.55f, 0.14f);
                DrawEmissiveCircle(ncx, ncy, nr, glow);
            }

            public void DrawRivet(float ncx, float ncy, float nr)
            {
                float cx = ncx * _size;
                float cy = ncy * _size;
                float r = Mathf.Max(2f, nr * _size);

                int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - r), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + r), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(cy - r), 0, _size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(cy + r), 0, _size - 1);

                for (int y = y0; y <= y1; y++)
                {
                    float dy = y - cy;
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) / r;
                        if (d <= 1f)
                        {
                            int idx = Idx(x, y);
                            float dome = Mathf.Sqrt(Mathf.Max(0f, 1f - d * d));
                            float shade = d > 0.78f ? 0.38f : Mathf.Lerp(0.75f, 0.96f, dome);
                            _c.Albedo[idx] = new Color(shade, shade, shade, 1f);
                            _c.Height[idx] = d > 0.78f ? 0.35f : 0.58f + dome * 0.24f;
                            _c.Metallic[idx] = 0.84f;
                            _c.Smoothness[idx] = 0.72f;
                        }
                    }
                }
            }

            public void DrawCornerRivets(float inset)
            {
                DrawRivet(inset, inset, 0.018f);
                DrawRivet(1f - inset, inset, 0.018f);
                DrawRivet(inset, 1f - inset, 0.018f);
                DrawRivet(1f - inset, 1f - inset, 0.018f);
            }

            public void DrawDiamond(float ncx, float ncy, float radius, Color col, float metallic, float smoothness, float heightDelta)
            {
                float cx = ncx * _size;
                float cy = ncy * _size;
                float r = radius * _size;

                int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - r), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + r), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(cy - r), 0, _size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(cy + r), 0, _size - 1);

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        if (Mathf.Abs(x - cx) + Mathf.Abs(y - cy) <= r)
                        {
                            int idx = Idx(x, y);
                            _c.Albedo[idx] = new Color(col.r, col.g, col.b, 1f);
                            _c.Height[idx] = Mathf.Clamp01(0.5f + heightDelta);
                            _c.Metallic[idx] = metallic;
                            _c.Smoothness[idx] = smoothness;
                        }
                    }
                }
            }

            public void DrawHexGrid(float ncx, float ncy, float nr, float cellSize, Color lineColor, Color emissive)
            {
                float cx = ncx * _size;
                float cy = ncy * _size;
                float r = nr * _size;
                float scale = 1f / Mathf.Max(0.04f, cellSize);

                int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - r), 0, _size - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + r), 0, _size - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(cy - r), 0, _size - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(cy + r), 0, _size - 1);

                const float sqrt3 = 1.7320508f;

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx;
                        float dy = y - cy;
                        if (dx * dx + dy * dy > r * r) continue;

                        // Exact Voronoi/Hexagonal distance field
                        float px = (dx / _size) * scale;
                        float py = (dy / _size) * scale;

                        float rx = 1f;
                        float ry = sqrt3;
                        float hx = rx * 0.5f;
                        float hy = ry * 0.5f;

                        float ax = Mathf.Repeat(px, rx) - hx;
                        float ay = Mathf.Repeat(py, ry) - hy;
                        float bx = Mathf.Repeat(px - hx, rx) - hx;
                        float by = Mathf.Repeat(py - hy, ry) - hy;

                        bool useA = (ax * ax + ay * ay) < (bx * bx + by * by);
                        float gx = Mathf.Abs(useA ? ax : bx);
                        float gy = Mathf.Abs(useA ? ay : by);

                        float hexDist = Mathf.Max(gx, gx * 0.5f + gy * (sqrt3 * 0.5f));
                        float hexEdge = Mathf.Abs(0.47f - hexDist);

                        if (hexEdge < 0.065f)
                        {
                            float glowAmt = 1f - (hexEdge / 0.065f);
                            int idx = Idx(x, y);
                            _c.Albedo[idx] = Color.Lerp(_c.Albedo[idx], lineColor, 0.85f);
                            _c.Emission[idx] = emissive * Mathf.Lerp(0.55f, 1.35f, glowAmt);
                            _c.Height[idx] = 0.62f;
                            _c.Smoothness[idx] = 0.88f;
                        }
                    }
                }
            }
        }
    }
}
